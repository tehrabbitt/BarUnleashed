// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Draw;

/// <summary>RGBA8888 image, row major, top to bottom.</summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
        Rgba = new byte[width * height * 4];
    }

    public PixelBuffer(int width, int height, byte[] rgba) : this(width, height)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA buffer length does not match the size.", nameof(rgba));
        Buffer.BlockCopy(rgba, 0, Rgba, 0, rgba.Length);
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public static PixelBuffer ForDisplay(DisplayTarget target)
    {
        var (w, h) = DisplayGeometry.SizeOf(target);
        return new PixelBuffer(w, h);
    }

    public static PixelBuffer FromFrame(ScreenFrame frame) => new(frame.Width, frame.Height, frame.ToRgba());

    public void SetPixel(int x, int y, byte r, byte g, byte b, byte a = 255)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
        var i = (y * Width + x) * 4;
        Rgba[i] = r;
        Rgba[i + 1] = g;
        Rgba[i + 2] = b;
        Rgba[i + 3] = a;
    }

    public (byte R, byte G, byte B, byte A) GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(x));
        var i = (y * Width + x) * 4;
        return (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]);
    }

    public void Clear(byte r = 0, byte g = 0, byte b = 0, byte a = 0)
    {
        for (var i = 0; i < Rgba.Length; i += 4)
        {
            Rgba[i] = r;
            Rgba[i + 1] = g;
            Rgba[i + 2] = b;
            Rgba[i + 3] = a;
        }
    }

    public bool FitsOn(DisplayTarget target)
    {
        var (w, h) = DisplayGeometry.SizeOf(target);
        return Width <= w && Height <= h;
    }
}
