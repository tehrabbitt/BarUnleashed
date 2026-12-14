// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Screen;
using BarUnleashed.Simulator;
using DrawElement = BarUnleashed.Core.Draw.DrawElement;

namespace BarUnleashed.App.Modules.Automation;

/// <summary>
/// Approximate 72 x 16 picture of a notification, built from the same draw plan the presenter sends. Text uses the
/// simulator's pixel fonts, so widths and letter shapes differ a little from the bar.
/// </summary>
public static class NotificationPreview
{
    public const int Width = 72;
    public const int Height = 16;

    public static ScreenImage Render(BarNotification n, RenderOptions? options = null)
    {
        var canvas = new Canvas(Width, Height);
        try
        {
            var plan = NotificationRenderer.Render(n, options ?? new RenderOptions(), 0);
            foreach (var e in plan.Draw.Elements.Where(e => e.Display is null or DisplayTarget.Front).OrderBy(e => e.ZIndex ?? 0))
                Draw(canvas, e, n, plan);
        }
        catch (Exception) { /* invalid image or colour: show what was drawn */ }
        return ToImage(canvas);
    }

    public static ScreenImage Glyph(string name)
    {
        var canvas = new Canvas(PixelGlyphs.Size, PixelGlyphs.Size);
        Blit(canvas, PixelGlyphs.Render(name), 0, 0);
        return ToImage(canvas);
    }

    private static void Draw(Canvas c, DrawElement e, BarNotification n, RenderPlan plan)
    {
        switch (e)
        {
            case RectangleElement r:
                if (r.FillColors is { Count: > 0 } fills)
                {
                    var (rx, ry) = Anchor(e, r.Width, r.Height);
                    c.Fill(rx, ry, r.Width, r.Height, Color(fills[0]));
                }
                break;
            case AnimationElement:
                for (var x = 0; x < Width; x += 6) c.Fill(x, 0, 3, Height, new Rgba(255, 92, 22, 60));
                break;
            case XpmBitmapElement when n.Icon is not null && PixelGlyphs.Exists(n.Icon):
            {
                BarColor? tint = n.IconColor is not null && BarColor.TryParse(n.IconColor, out var ic) ? ic : null;
                var glyph = PixelGlyphs.Render(n.Icon, tint);
                var (gx, gy) = Anchor(e, glyph.Width, glyph.Height);
                Blit(c, glyph, gx, gy);
                break;
            }
            case ImageElement img when plan.Uploads.FirstOrDefault(u => u.FileName == img.Path) is { } up:
            {
                var buf = PngDecoder.Decode(up.Content);
                var (ix, iy) = Anchor(e, buf.Width, buf.Height);
                Blit(c, buf, ix, iy);
                break;
            }
            case TextElement t:
            {
                var font = t.Font is DrawFont.Tiny or DrawFont.Small ? PixelFont.Small : PixelFont.Normal;
                var w = Math.Min(font.Measure(t.Text), t.Width ?? int.MaxValue);
                var (tx, ty) = Anchor(e, w, font.Height);
                font.Draw(c, tx, ty, t.Text, Color(t.Color), t.Width ?? int.MaxValue);
                break;
            }
        }
    }

    private static (int X, int Y) Anchor(DrawElement e, int w, int h)
    {
        int x = e.X ?? 0, y = e.Y ?? 0;
        var a = e.Align ?? DrawAlign.TopLeft;
        if (a is DrawAlign.TopMid or DrawAlign.Center or DrawAlign.BottomMid) x -= w / 2;
        else if (a is DrawAlign.TopRight or DrawAlign.MidRight or DrawAlign.BottomRight) x -= w;
        if (a is DrawAlign.MidLeft or DrawAlign.Center or DrawAlign.MidRight) y -= h / 2;
        else if (a is DrawAlign.BottomLeft or DrawAlign.BottomMid or DrawAlign.BottomRight) y -= h;
        return (x, y);
    }

    private static Rgba Color(string? s) =>
        BarColor.TryParse(s, out var c) ? new Rgba(c.R, c.G, c.B, c.A) : new Rgba(255, 255, 255);

    private static void Blit(Canvas c, PixelBuffer src, int x0, int y0)
    {
        for (var y = 0; y < src.Height; y++)
            for (var x = 0; x < src.Width; x++)
            {
                var (r, g, b, a) = src.GetPixel(x, y);
                if (a > 0) c.Blend(x0 + x, y0 + y, new Rgba(r, g, b, a));
            }
    }

    private static ScreenImage ToImage(Canvas c)
    {
        var bgra = new byte[c.Width * c.Height * 4];
        for (var i = 0; i < c.Width * c.Height; i++)
        {
            bgra[i * 4] = c.Rgb[i * 3 + 2];
            bgra[i * 4 + 1] = c.Rgb[i * 3 + 1];
            bgra[i * 4 + 2] = c.Rgb[i * 3];
            bgra[i * 4 + 3] = 255;
        }
        return new ScreenImage(c.Width, c.Height, bgra);
    }
}
