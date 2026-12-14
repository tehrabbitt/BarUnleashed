// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using BarUnleashed.Core.Draw;

namespace BarUnleashed.Automation.Notifications;

public sealed class ImageDecodeException(string message) : Exception(message);

/// <summary>
/// Small PNG reader for client supplied icons: 8 bit grey, grey+alpha, RGB, RGBA and 1..8 bit palette images,
/// non interlaced. Dimensions and inflated size are capped so a hostile file cannot exhaust memory.
/// </summary>
public static class PngDecoder
{
    public const int MaxDimension = 1024;
    private const int MaxInflatedBytes = 8 * 1024 * 1024;
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Accepts raw base64 or a "data:image/png;base64," URI.</summary>
    public static PixelBuffer DecodeBase64(string data)
    {
        var s = data.Trim();
        if (s.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = s.IndexOf(',');
            if (comma < 0 || !s[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase))
                throw new ImageDecodeException("Only base64 data URIs are supported.");
            s = s[(comma + 1)..];
        }
        byte[] bytes;
        try { bytes = Convert.FromBase64String(s); }
        catch (FormatException) { throw new ImageDecodeException("Image is not valid base64."); }
        return Decode(bytes);
    }

    public static PixelBuffer Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature)) throw new ImageDecodeException("Not a PNG file.");
        int width = 0, height = 0, bitDepth = 0, colorType = -1;
        byte[]? palette = null;
        byte[]? paletteAlpha = null;
        using var idat = new MemoryStream();
        var pos = 8;
        var seenEnd = false;
        while (pos + 8 <= png.Length && !seenEnd)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(png[pos..]);
            if (len < 0 || pos + 12L + len > png.Length) throw new ImageDecodeException("Truncated PNG chunk.");
            var type = png.Slice(pos + 4, 4);
            var body = png.Slice(pos + 8, len);
            pos += 12 + len;
            if (type.SequenceEqual("IHDR"u8))
            {
                if (len != 13) throw new ImageDecodeException("Bad IHDR.");
                width = BinaryPrimitives.ReadInt32BigEndian(body);
                height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                bitDepth = body[8];
                colorType = body[9];
                if (body[10] != 0 || body[11] != 0) throw new ImageDecodeException("Unsupported PNG compression or filter.");
                if (body[12] != 0) throw new ImageDecodeException("Interlaced PNG is not supported.");
                if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
                    throw new ImageDecodeException($"Image must be 1..{MaxDimension} pixels in each direction.");
                var ok = colorType switch
                {
                    0 or 2 or 4 or 6 => bitDepth == 8,
                    3 => bitDepth is 1 or 2 or 4 or 8,
                    _ => false,
                };
                if (!ok) throw new ImageDecodeException("Unsupported PNG colour type or bit depth (use 8 bit RGB, RGBA, grey or palette).");
            }
            else if (type.SequenceEqual("PLTE"u8)) palette = body.ToArray();
            else if (type.SequenceEqual("tRNS"u8)) paletteAlpha = body.ToArray();
            else if (type.SequenceEqual("IDAT"u8))
            {
                if (idat.Length + len > MaxInflatedBytes) throw new ImageDecodeException("Image data too large.");
                idat.Write(body);
            }
            else if (type.SequenceEqual("IEND"u8)) seenEnd = true;
        }
        if (colorType < 0) throw new ImageDecodeException("Missing IHDR.");
        if (colorType == 3 && palette is null) throw new ImageDecodeException("Missing palette.");

        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var bitsPerPixel = channels * bitDepth;
        var stride = (width * bitsPerPixel + 7) / 8;
        var bpp = Math.Max(1, bitsPerPixel / 8);
        var expected = (long)(stride + 1) * height;
        if (expected > MaxInflatedBytes) throw new ImageDecodeException("Image too large.");

        var raw = new byte[expected];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var read = 0;
            while (read < raw.Length)
            {
                int n;
                try { n = z.Read(raw, read, raw.Length - read); }
                catch (InvalidDataException) { throw new ImageDecodeException("Corrupt PNG data."); }
                if (n == 0) break;
                read += n;
            }
            if (read < raw.Length) throw new ImageDecodeException("PNG data ends early.");
        }

        var prev = new byte[stride];
        var cur = new byte[stride];
        var output = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (stride + 1);
            var filter = raw[rowStart];
            Array.Copy(raw, rowStart + 1, cur, 0, stride);
            Unfilter(filter, cur, prev, bpp);
            for (var x = 0; x < width; x++)
            {
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0: r = g = b = cur[x]; break;
                    case 4: r = g = b = cur[x * 2]; a = cur[x * 2 + 1]; break;
                    case 2: r = cur[x * 3]; g = cur[x * 3 + 1]; b = cur[x * 3 + 2]; break;
                    case 6: r = cur[x * 4]; g = cur[x * 4 + 1]; b = cur[x * 4 + 2]; a = cur[x * 4 + 3]; break;
                    default:
                        var idx = SampleIndex(cur, x, bitDepth);
                        if (idx * 3 + 2 >= palette!.Length) throw new ImageDecodeException("Palette index out of range.");
                        r = palette[idx * 3]; g = palette[idx * 3 + 1]; b = palette[idx * 3 + 2];
                        if (paletteAlpha is not null && idx < paletteAlpha.Length) a = paletteAlpha[idx];
                        break;
                }
                output.SetPixel(x, y, r, g, b, a);
            }
            (prev, cur) = (cur, prev);
        }
        return output;
    }

    private static int SampleIndex(byte[] row, int x, int depth)
    {
        if (depth == 8) return row[x];
        var perByte = 8 / depth;
        var b = row[x / perByte];
        var shift = 8 - depth * (x % perByte + 1);
        return (b >> shift) & ((1 << depth) - 1);
    }

    private static void Unfilter(byte filter, byte[] cur, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0: return;
            case 1:
                for (var i = bpp; i < cur.Length; i++) cur[i] += cur[i - bpp];
                return;
            case 2:
                for (var i = 0; i < cur.Length; i++) cur[i] += prev[i];
                return;
            case 3:
                for (var i = 0; i < cur.Length; i++)
                    cur[i] += (byte)(((i >= bpp ? cur[i - bpp] : 0) + prev[i]) / 2);
                return;
            case 4:
                for (var i = 0; i < cur.Length; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                return;
            default:
                throw new ImageDecodeException("Bad PNG filter.");
        }
    }
}

public static class ImageScaler
{
    /// <summary>Scales to fit inside the box, keeping the aspect ratio, with area averaging. Never enlarges past 4x.</summary>
    public static PixelBuffer Fit(PixelBuffer src, int maxWidth, int maxHeight)
    {
        var scale = Math.Min((double)maxWidth / src.Width, (double)maxHeight / src.Height);
        scale = Math.Min(scale, 4.0);
        var w = Math.Clamp((int)Math.Round(src.Width * scale), 1, maxWidth);
        var h = Math.Clamp((int)Math.Round(src.Height * scale), 1, maxHeight);
        if (w == src.Width && h == src.Height) return src;
        var dst = new PixelBuffer(w, h);
        var sx = (double)src.Width / w;
        var sy = (double)src.Height / h;
        for (var y = 0; y < h; y++)
        {
            int y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, (int)Math.Ceiling((y + 1) * sy));
            for (var x = 0; x < w; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, (int)Math.Ceiling((x + 1) * sx));
                long r = 0, g = 0, b = 0, a = 0, n = 0;
                for (var yy = y0; yy < Math.Min(y1, src.Height); yy++)
                    for (var xx = x0; xx < Math.Min(x1, src.Width); xx++)
                    {
                        var (pr, pg, pb, pa) = src.GetPixel(xx, yy);
                        r += pr * pa; g += pg * pa; b += pb * pa; a += pa; n++;
                    }
                if (n == 0 || a == 0) continue;
                dst.SetPixel(x, y, (byte)(r / a), (byte)(g / a), (byte)(b / a), (byte)(a / n));
            }
        }
        return dst;
    }
}
