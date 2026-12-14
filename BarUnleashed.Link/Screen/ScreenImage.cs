// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Link.Screen;

public enum DisplayKind
{
    Front = 0,
    Back = 1,
}

public enum FrameEncoding
{
    Plain = 0,
    RunLength = 1,
    Deflate = 2,
    DeflateRunLength = 3,
}

public enum FramePixelFormat
{
    Rgb888 = 0,
    L8 = 1,
    L4 = 2,
}

public static class DisplayGeometry
{
    public const int FrontWidth = 72;
    public const int FrontHeight = 16;
    public const int BackWidth = 160;
    public const int BackHeight = 80;

    public static (int Width, int Height) Of(DisplayKind display) =>
        display == DisplayKind.Back ? (BackWidth, BackHeight) : (FrontWidth, FrontHeight);

    public static int RawLength(FramePixelFormat format, int width, int height) => format switch
    {
        FramePixelFormat.Rgb888 => width * height * 3,
        FramePixelFormat.L8 => width * height,
        FramePixelFormat.L4 => (width * height + 1) / 2,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    // Block size used by the device run-length coder: 3 for RGB888, 2 for L4, 1 for L8.
    public static int RunLengthBlockSize(FramePixelFormat format) => format switch
    {
        FramePixelFormat.Rgb888 => 3,
        FramePixelFormat.L4 => 2,
        _ => 1,
    };
}

/// <summary>Decoded picture, 4 bytes per pixel in B, G, R, A order, rows top to bottom.</summary>
public sealed class ScreenImage
{
    public ScreenImage(int width, int height, byte[] bgra)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(bgra);
        if (bgra.Length != width * height * 4)
            throw new ArgumentException($"Expected {width * height * 4} bytes, got {bgra.Length}.", nameof(bgra));
        Width = width;
        Height = height;
        Bgra = bgra;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }
    public int Stride => Width * 4;

    public static ScreenImage CreateBlank(int width, int height)
    {
        var data = new byte[width * height * 4];
        for (var i = 3; i < data.Length; i += 4) data[i] = 0xFF;
        return new ScreenImage(width, height, data);
    }

    public (byte R, byte G, byte B) GetPixel(int x, int y)
    {
        var i = (y * Width + x) * 4;
        return (Bgra[i + 2], Bgra[i + 1], Bgra[i]);
    }

    public void SetPixel(int x, int y, byte r, byte g, byte b)
    {
        var i = (y * Width + x) * 4;
        Bgra[i] = b;
        Bgra[i + 1] = g;
        Bgra[i + 2] = r;
        Bgra[i + 3] = 0xFF;
    }

    public byte[] ToRgba()
    {
        var o = new byte[Bgra.Length];
        for (var i = 0; i < o.Length; i += 4)
        {
            o[i] = Bgra[i + 2];
            o[i + 1] = Bgra[i + 1];
            o[i + 2] = Bgra[i];
            o[i + 3] = Bgra[i + 3];
        }
        return o;
    }

    public bool ContentEquals(ScreenImage? other) =>
        other is not null && other.Width == Width && other.Height == Height && other.Bgra.AsSpan().SequenceEqual(Bgra);
}
