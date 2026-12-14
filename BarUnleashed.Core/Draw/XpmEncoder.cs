// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace BarUnleashed.Core.Draw;

/// <summary>
/// Builds XPM2 text for <see cref="XpmBitmapElement"/>: at most 32 colours, one character per pixel.
/// Pixels with alpha below 128 become transparent ("None").
/// </summary>
public static class XpmEncoder
{
    private const string Symbols = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public static string Encode(PixelBuffer image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var palette = new Dictionary<int, char>();
        var rows = new StringBuilder();
        var hasTransparent = false;

        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var (r, g, b, a) = image.GetPixel(x, y);
                if (a < 128)
                {
                    hasTransparent = true;
                    rows.Append(' ');
                    continue;
                }
                var key = (r << 16) | (g << 8) | b;
                if (!palette.TryGetValue(key, out var sym))
                {
                    if (palette.Count + (hasTransparent ? 1 : 0) >= DrawRules.MaxXpmColors)
                        throw new InvalidOperationException($"Image has more than {DrawRules.MaxXpmColors} colours; reduce the palette first.");
                    sym = Symbols[palette.Count];
                    palette[key] = sym;
                }
                rows.Append(sym);
            }
            rows.Append('\n');
        }

        var colors = palette.Count + (hasTransparent ? 1 : 0);
        if (colors > DrawRules.MaxXpmColors)
            throw new InvalidOperationException($"Image has more than {DrawRules.MaxXpmColors} colours; reduce the palette first.");

        var sb = new StringBuilder();
        sb.Append("! XPM2\n");
        sb.Append(image.Width).Append(' ').Append(image.Height).Append(' ').Append(colors).Append(" 1\n");
        if (hasTransparent) sb.Append("  c None\n");
        foreach (var (key, sym) in palette)
            sb.Append(sym).Append(" c #").Append(key.ToString("X6")).Append('\n');
        sb.Append(rows);
        return sb.ToString().TrimEnd('\n');
    }
}
