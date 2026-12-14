// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace BarUnleashed.Core.Draw;

/// <summary>Minimal dependency free PNG writer: 8 bit RGBA, RGB or greyscale, no interlace.</summary>
public static class PngEncoder
{
    public enum ColorMode { Rgba, Rgb, Grey }

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Front display statuses: RGBA. Back display: Grey (luma of the RGB values).</summary>
    public static byte[] Encode(PixelBuffer image, ColorMode mode = ColorMode.Rgba)
    {
        ArgumentNullException.ThrowIfNull(image);
        var channels = mode switch { ColorMode.Rgba => 4, ColorMode.Rgb => 3, _ => 1 };
        var colorType = mode switch { ColorMode.Rgba => (byte)6, ColorMode.Rgb => (byte)2, _ => (byte)0 };

        var raw = new byte[(image.Width * channels + 1) * image.Height];
        var o = 0;
        for (var y = 0; y < image.Height; y++)
        {
            raw[o++] = 0;
            for (var x = 0; x < image.Width; x++)
            {
                var i = (y * image.Width + x) * 4;
                byte r = image.Rgba[i], g = image.Rgba[i + 1], b = image.Rgba[i + 2], a = image.Rgba[i + 3];
                switch (mode)
                {
                    case ColorMode.Rgba:
                        raw[o++] = r; raw[o++] = g; raw[o++] = b; raw[o++] = a;
                        break;
                    case ColorMode.Rgb:
                        raw[o++] = r; raw[o++] = g; raw[o++] = b;
                        break;
                    default:
                        raw[o++] = (byte)((r * 299 + g * 587 + b * 114 + 500) / 1000 * a / 255);
                        break;
                }
            }
        }

        using var ms = new MemoryStream();
        ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
        ihdr[8] = 8;
        ihdr[9] = colorType;
        WriteChunk(ms, "IHDR", ihdr);

        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true))
                zs.Write(raw);
            WriteChunk(ms, "IDAT", z.ToArray());
        }
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = Crc32(typeBytes, data);
        Span<byte> c = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc);
        s.Write(c);
    }

    internal static uint Crc32(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var x in a) crc = CrcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
        foreach (var x in b) crc = CrcTable[(crc ^ x) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
}
