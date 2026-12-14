// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public sealed class RgbaImage(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Pixels { get; } = new byte[width * height * 4];

    public void Set(int x, int y, byte r, byte g, byte b, byte a)
    {
        int i = (y * Width + x) * 4;
        Pixels[i] = r; Pixels[i + 1] = g; Pixels[i + 2] = b; Pixels[i + 3] = a;
    }
}

/// <summary>Minimal non-interlaced PNG decoder, enough for status images.</summary>
public static class Png
{
    static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool TryReadSize(byte[] data, out int width, out int height)
    {
        width = height = 0;
        if (data.Length < 24 || !data.AsSpan(0, 8).SequenceEqual(Signature)) return false;
        if (data[12] != 'I' || data[13] != 'H' || data[14] != 'D' || data[15] != 'R') return false;
        width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
        height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
        return width > 0 && height > 0;
    }

    public static RgbaImage? Decode(byte[] data)
    {
        try { return DecodeCore(data); }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentException or IOException) { return null; }
    }

    static RgbaImage? DecodeCore(byte[] data)
    {
        if (!TryReadSize(data, out int w, out int h) || w > 4096 || h > 4096) return null;
        int depth = 0, colorType = 0, interlace = 0;
        byte[]? palette = null, trns = null;
        using var idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            if (len < 0 || pos + 12 + len > data.Length) return null;
            var chunk = data.AsSpan(pos + 8, len);
            switch (type)
            {
                case "IHDR": depth = chunk[8]; colorType = chunk[9]; interlace = chunk[12]; break;
                case "PLTE": palette = chunk.ToArray(); break;
                case "tRNS": trns = chunk.ToArray(); break;
                case "IDAT": idat.Write(chunk); break;
            }
            pos += 12 + len;
            if (type == "IEND") break;
        }
        if (interlace != 0) return null;
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (channels == 0 || depth is not (1 or 2 or 4 or 8 or 16)) return null;
        if (colorType == 3 && palette == null) return null;
        int bitsPerPixel = channels * depth;
        int stride = (w * bitsPerPixel + 7) / 8;
        int bpp = Math.Max(1, bitsPerPixel / 8);

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new byte[(stride + 1) * h];
        int read = 0;
        while (read < raw.Length)
        {
            int n = z.Read(raw, read, raw.Length - read);
            if (n == 0) return null;
            read += n;
        }

        var prev = new byte[stride];
        var cur = new byte[stride];
        var img = new RgbaImage(w, h);
        for (int y = 0; y < h; y++)
        {
            int filter = raw[y * (stride + 1)];
            Array.Copy(raw, y * (stride + 1) + 1, cur, 0, stride);
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? cur[x - bpp] : 0, b = prev[x], c = x >= bpp ? prev[x - bpp] : 0;
                cur[x] = filter switch
                {
                    0 => cur[x],
                    1 => (byte)(cur[x] + a),
                    2 => (byte)(cur[x] + b),
                    3 => (byte)(cur[x] + ((a + b) >> 1)),
                    4 => (byte)(cur[x] + Paeth(a, b, c)),
                    _ => throw new InvalidDataException(),
                };
            }
            for (int x = 0; x < w; x++)
            {
                int Sample(int ch)
                {
                    int bit = (x * channels + ch) * depth;
                    if (depth == 16) return cur[bit / 8];
                    if (depth == 8) return cur[bit / 8];
                    int v = (cur[bit / 8] >> (8 - depth - bit % 8)) & ((1 << depth) - 1);
                    return colorType == 3 ? v : v * 255 / ((1 << depth) - 1);
                }
                switch (colorType)
                {
                    case 0:
                    {
                        int g = Sample(0);
                        img.Set(x, y, (byte)g, (byte)g, (byte)g, 255);
                        break;
                    }
                    case 2: img.Set(x, y, (byte)Sample(0), (byte)Sample(1), (byte)Sample(2), 255); break;
                    case 3:
                    {
                        int idx = Sample(0);
                        if (idx * 3 + 2 >= palette!.Length) return null;
                        byte alpha = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
                        img.Set(x, y, palette[idx * 3], palette[idx * 3 + 1], palette[idx * 3 + 2], alpha);
                        break;
                    }
                    case 4:
                    {
                        int g = Sample(0);
                        img.Set(x, y, (byte)g, (byte)g, (byte)g, (byte)Sample(1));
                        break;
                    }
                    default: img.Set(x, y, (byte)Sample(0), (byte)Sample(1), (byte)Sample(2), (byte)Sample(3)); break;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return img;
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Encodes an RGB image as an uncompressed-filter PNG (used by the self test).</summary>
    public static byte[] Encode(RgbaImage img)
    {
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, img.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), img.Height);
        ihdr[8] = 8; ihdr[9] = 6;
        WriteChunk(ms, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
        {
            for (int y = 0; y < img.Height; y++)
            {
                z.WriteByte(0);
                z.Write(img.Pixels, y * img.Width * 4, img.Width * 4);
            }
        }
        WriteChunk(ms, "IDAT", raw.ToArray());
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc32(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    static uint Crc32(byte[] a, byte[] b)
    {
        uint c = 0xFFFFFFFF;
        foreach (var arr in new[] { a, b })
            foreach (byte x in arr)
            {
                c ^= x;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
        return c ^ 0xFFFFFFFF;
    }
}

/// <summary>XPM2 text bitmap parser.</summary>
public static class Xpm
{
    public static RgbaImage? Parse(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
        if (lines.Count > 0 && lines[0].StartsWith("!")) lines.RemoveAt(0);
        if (lines.Count == 0) return null;
        var header = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (header.Length < 4 || !int.TryParse(header[0], out int w) || !int.TryParse(header[1], out int h)
            || !int.TryParse(header[2], out int n) || !int.TryParse(header[3], out int cpp)) return null;
        if (w < 1 || h < 1 || w > 4096 || h > 4096 || n < 1 || n > 32 || cpp < 1 || cpp > 4) return null;
        if (lines.Count < 1 + n + h) return null;
        var colors = new Dictionary<string, (byte r, byte g, byte b, byte a)>(StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            string line = lines[1 + i];
            if (line.Length < cpp) return null;
            string key = line[..cpp];
            var m = Regex.Match(line[cpp..], @"\bc\s+(#[0-9A-Fa-f]{6}|None|none|black|white)");
            if (!m.Success) return null;
            string v = m.Groups[1].Value;
            colors[key] = v.ToLowerInvariant() switch
            {
                "none" => (0, 0, 0, 0),
                "black" => (0, 0, 0, 255),
                "white" => (255, 255, 255, 255),
                _ => (Convert.ToByte(v.Substring(1, 2), 16), Convert.ToByte(v.Substring(3, 2), 16), Convert.ToByte(v.Substring(5, 2), 16), 255),
            };
        }
        var img = new RgbaImage(w, h);
        for (int y = 0; y < h; y++)
        {
            string row = lines[1 + n + y];
            if (row.Length < w * cpp) return null;
            for (int x = 0; x < w; x++)
            {
                if (!colors.TryGetValue(row.Substring(x * cpp, cpp), out var c)) return null;
                img.Set(x, y, c.r, c.g, c.b, c.a);
            }
        }
        return img;
    }
}
