// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;

namespace BarUnleashed.Link.Screen;

public sealed record EncodedFrame(FrameEncoding Encoding, FramePixelFormat PixelFormat, int Width, int Height, byte[] Data);

public static class FrameDecoder
{
    /// <summary>Undo the transfer encoding and return raw pixel bytes in the given pixel format.</summary>
    public static byte[] DecodeRaw(FrameEncoding encoding, FramePixelFormat format, int width, int height, ReadOnlySpan<byte> data)
    {
        var expected = DisplayGeometry.RawLength(format, width, height);
        return encoding switch
        {
            FrameEncoding.Plain => data.ToArray(),
            FrameEncoding.RunLength => DecodeRle(data, format, expected),
            FrameEncoding.Deflate => Inflate(data),
            FrameEncoding.DeflateRunLength => DecodeRle(Inflate(data), format, expected),
            _ => throw new InvalidDataException($"Unknown frame encoding {(int)encoding}."),
        };
    }

    public static ScreenImage Decode(FrameEncoding encoding, FramePixelFormat format, int width, int height, ReadOnlySpan<byte> data)
    {
        if (width <= 0 || height <= 0) throw new InvalidDataException("Frame has no size.");
        var raw = DecodeRaw(encoding, format, width, height, data);
        return ToImage(format, width, height, raw);
    }

    public static ScreenImage ToImage(FramePixelFormat format, int width, int height, ReadOnlySpan<byte> raw)
    {
        var expected = DisplayGeometry.RawLength(format, width, height);
        if (raw.Length < expected)
            throw new InvalidDataException($"Frame has {raw.Length} pixel bytes, expected {expected}.");

        var px = width * height;
        var o = new byte[px * 4];
        switch (format)
        {
            case FramePixelFormat.Rgb888:
                for (int p = 0, s = 0, d = 0; p < px; p++, s += 3, d += 4)
                {
                    o[d] = raw[s];
                    o[d + 1] = raw[s + 1];
                    o[d + 2] = raw[s + 2];
                    o[d + 3] = 0xFF;
                }
                break;
            case FramePixelFormat.L8:
                for (int p = 0, d = 0; p < px; p++, d += 4)
                {
                    var g = raw[p];
                    o[d] = g; o[d + 1] = g; o[d + 2] = g; o[d + 3] = 0xFF;
                }
                break;
            case FramePixelFormat.L4:
                for (int p = 0, d = 0; p < px; p++, d += 4)
                {
                    var b = raw[p >> 1];
                    var nib = (p & 1) == 0 ? b & 0x0F : b >> 4;
                    var g = (byte)(nib * 17);
                    o[d] = g; o[d + 1] = g; o[d + 2] = g; o[d + 3] = 0xFF;
                }
                break;
            default:
                throw new InvalidDataException($"Unknown pixel format {(int)format}.");
        }
        return new ScreenImage(width, height, o);
    }

    private static byte[] DecodeRle(ReadOnlySpan<byte> data, FramePixelFormat format, int expected)
    {
        var block = DisplayGeometry.RunLengthBlockSize(format);
        try
        {
            return RunLength.Decode(data, block, expected);
        }
        catch (InvalidDataException) when (format == FramePixelFormat.L4)
        {
            // Some clients assume a block size of 1 for L4. Accept either.
            return RunLength.Decode(data, 1, expected);
        }
    }

    private static byte[] Inflate(ReadOnlySpan<byte> data)
    {
        using var input = new MemoryStream(data.ToArray());
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }
}

public static class FrameEncoder
{
    /// <summary>Encode raw pixels like the device does: run-length when it is smaller, plain otherwise.</summary>
    public static EncodedFrame Encode(FramePixelFormat format, int width, int height, ReadOnlySpan<byte> raw, bool allowRunLength = true)
    {
        var expected = DisplayGeometry.RawLength(format, width, height);
        if (raw.Length != expected)
            throw new ArgumentException($"Expected {expected} raw bytes, got {raw.Length}.", nameof(raw));
        if (allowRunLength)
        {
            var block = DisplayGeometry.RunLengthBlockSize(format);
            if (raw.Length % block == 0)
            {
                var rle = RunLength.Encode(raw, block);
                if (rle.Length < raw.Length)
                    return new EncodedFrame(FrameEncoding.RunLength, format, width, height, rle);
            }
        }
        return new EncodedFrame(FrameEncoding.Plain, format, width, height, raw.ToArray());
    }

    public static EncodedFrame Encode(ScreenImage image, FrameEncoding encoding)
    {
        var raw = ToBgr24(image);
        var block = DisplayGeometry.RunLengthBlockSize(FramePixelFormat.Rgb888);
        var data = encoding switch
        {
            FrameEncoding.Plain => raw,
            FrameEncoding.RunLength => RunLength.Encode(raw, block),
            FrameEncoding.Deflate => Deflate(raw),
            FrameEncoding.DeflateRunLength => Deflate(RunLength.Encode(raw, block)),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
        };
        return new EncodedFrame(encoding, FramePixelFormat.Rgb888, image.Width, image.Height, data);
    }

    public static EncodedFrame Encode(ScreenImage image) =>
        Encode(FramePixelFormat.Rgb888, image.Width, image.Height, ToBgr24(image));

    /// <summary>Device frame buffer layout for the front display: B, G, R per pixel.</summary>
    public static byte[] ToBgr24(ScreenImage image)
    {
        var px = image.Width * image.Height;
        var o = new byte[px * 3];
        for (int p = 0, s = 0, d = 0; p < px; p++, s += 4, d += 3)
        {
            o[d] = image.Bgra[s];
            o[d + 1] = image.Bgra[s + 1];
            o[d + 2] = image.Bgra[s + 2];
        }
        return o;
    }

    /// <summary>Pack to 4 bit grey, two pixels per byte, low nibble first.</summary>
    public static byte[] ToL4(ScreenImage image)
    {
        var px = image.Width * image.Height;
        var o = new byte[(px + 1) / 2];
        for (var p = 0; p < px; p++)
        {
            var s = p * 4;
            var lum = (image.Bgra[s] * 114 + image.Bgra[s + 1] * 587 + image.Bgra[s + 2] * 299) / 1000;
            var nib = (byte)((lum + 8) / 17);
            if ((p & 1) == 0) o[p >> 1] |= nib;
            else o[p >> 1] |= (byte)(nib << 4);
        }
        return o;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(data);
        return output.ToArray();
    }
}

/// <summary>Decoder for the body of GET /api/screen: base64 of the raw frame buffer, no BMP header despite the content type.</summary>
public static class ScreenSnapshotDecoder
{
    public static ScreenImage Decode(string body, DisplayKind display)
    {
        ArgumentNullException.ThrowIfNull(body);
        var cleaned = new string(body.Where(c => !char.IsWhiteSpace(c) && c != '"').ToArray());
        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(cleaned);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Screen snapshot body is not valid base64.", ex);
        }
        return DecodeRaw(raw, display);
    }

    public static ScreenImage DecodeRaw(ReadOnlySpan<byte> raw, DisplayKind display)
    {
        var (w, h) = DisplayGeometry.Of(display);
        var data = StripBmpHeader(raw);
        if (display == DisplayKind.Front)
            return FrameDecoder.ToImage(FramePixelFormat.Rgb888, w, h, data);
        if (data.Length >= w * h)
            return FrameDecoder.ToImage(FramePixelFormat.L8, w, h, data);
        return FrameDecoder.ToImage(FramePixelFormat.L4, w, h, data);
    }

    public static string Encode(ScreenImage image, DisplayKind display)
    {
        var raw = display == DisplayKind.Front ? FrameEncoder.ToBgr24(image) : FrameEncoder.ToL4(image);
        return Convert.ToBase64String(raw);
    }

    // Lenient: if a future firmware adds a real BMP header, skip to the pixel data offset.
    private static ReadOnlySpan<byte> StripBmpHeader(ReadOnlySpan<byte> raw)
    {
        if (raw.Length > 54 && raw[0] == (byte)'B' && raw[1] == (byte)'M')
        {
            var size = BitConverter.ToInt32(raw.Slice(2, 4));
            var offset = BitConverter.ToInt32(raw.Slice(10, 4));
            if (size == raw.Length && offset > 0 && offset < raw.Length) return raw[offset..];
        }
        return raw;
    }
}
