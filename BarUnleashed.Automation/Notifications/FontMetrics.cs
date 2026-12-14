// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Notifications;

/// <summary>
/// Advance widths in pixels of the printable ASCII glyphs (0x20..0x7E) of the bar fonts, derived from the
/// OFL-1.1 TTF files in the firmware tree at the sizes its convert script uses. Used to decide when to scroll.
/// </summary>
public static class FontMetrics
{
    private static readonly Dictionary<DrawFont, byte[]> Advances = new()
    {
        [DrawFont.Tiny] = [3, 2, 4, 6, 4, 5, 5, 2, 3, 3, 4, 4, 2, 4, 2, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 2, 2, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 5, 4, 6, 5, 5, 4, 5, 4, 4, 4, 5, 6, 6, 4, 6, 5, 3, 5, 3, 4, 4, 3, 4, 4, 4, 4, 4, 3, 3, 4, 2, 2, 4, 2, 6, 4, 4, 4, 4, 3, 4, 4, 4, 4, 6, 4, 4, 4, 4, 2, 4, 5],
        [DrawFont.Small] = [2, 2, 4, 6, 4, 5, 5, 2, 3, 3, 4, 4, 2, 3, 2, 3, 4, 3, 4, 4, 4, 4, 4, 4, 4, 4, 2, 3, 4, 4, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 2, 4, 5, 4, 6, 5, 5, 5, 5, 5, 5, 4, 5, 4, 6, 4, 4, 4, 3, 3, 3, 4, 4, 2, 4, 4, 4, 4, 4, 3, 4, 4, 2, 3, 4, 2, 6, 4, 4, 4, 4, 3, 4, 3, 4, 4, 6, 4, 4, 4, 4, 2, 4, 5],
        [DrawFont.Normal] = [5, 3, 4, 6, 6, 8, 7, 2, 3, 3, 4, 6, 3, 4, 4, 5, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 2, 3, 4, 6, 4, 6, 8, 6, 6, 6, 6, 6, 6, 6, 6, 4, 5, 6, 5, 8, 6, 6, 6, 6, 6, 6, 6, 6, 6, 8, 6, 6, 6, 3, 5, 3, 6, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 5, 4, 6, 5, 5, 5, 5, 4, 5, 5, 5, 6, 6, 6, 5, 5, 4, 3, 4, 6],
        [DrawFont.Condensed] = [5, 3, 4, 6, 6, 8, 7, 2, 3, 3, 4, 6, 3, 4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 2, 3, 4, 6, 4, 6, 8, 6, 6, 6, 6, 6, 6, 6, 6, 4, 5, 6, 5, 8, 6, 6, 6, 6, 6, 6, 6, 6, 6, 8, 6, 6, 6, 3, 5, 3, 6, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 5, 4, 6, 5, 5, 5, 5, 4, 5, 5, 5, 6, 6, 6, 5, 5, 4, 3, 4, 6],
        [DrawFont.Bold] = [5, 4, 4, 8, 9, 9, 8, 2, 4, 4, 4, 7, 3, 4, 4, 6, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 2, 3, 5, 7, 5, 7, 10, 7, 7, 7, 7, 6, 6, 7, 7, 5, 6, 7, 6, 10, 8, 7, 7, 7, 7, 7, 7, 7, 8, 11, 7, 7, 7, 4, 6, 4, 7, 5, 5, 6, 6, 6, 6, 6, 6, 6, 6, 5, 5, 6, 5, 8, 6, 6, 6, 6, 5, 6, 6, 6, 7, 8, 7, 6, 6, 5, 4, 5, 6],
        [DrawFont.Large] = [6, 3, 4, 9, 8, 10, 9, 2, 4, 4, 6, 6, 3, 4, 4, 6, 7, 5, 7, 7, 7, 7, 7, 7, 7, 7, 2, 3, 5, 6, 5, 6, 10, 8, 7, 7, 8, 7, 7, 8, 8, 4, 7, 7, 7, 10, 8, 8, 7, 8, 7, 7, 8, 8, 8, 10, 8, 8, 7, 3, 6, 3, 6, 6, 6, 6, 6, 6, 6, 6, 5, 6, 6, 4, 4, 6, 4, 8, 6, 6, 6, 6, 5, 6, 5, 6, 6, 10, 6, 6, 6, 4, 2, 4, 8],
        [DrawFont.ExtraLarge] = [4, 3, 6, 10, 9, 11, 10, 3, 5, 5, 7, 7, 3, 4, 3, 6, 8, 5, 8, 8, 8, 8, 8, 8, 8, 8, 3, 3, 5, 7, 5, 7, 12, 8, 8, 8, 8, 7, 7, 8, 8, 5, 7, 8, 7, 9, 8, 8, 8, 8, 8, 8, 7, 8, 9, 9, 8, 8, 7, 4, 6, 4, 8, 5, 4, 8, 8, 8, 8, 7, 7, 8, 8, 5, 7, 8, 7, 9, 8, 8, 8, 8, 8, 8, 7, 8, 9, 9, 8, 8, 7, 6, 3, 6, 8],
        [DrawFont.Global] = [3, 2, 4, 7, 6, 6, 6, 2, 3, 3, 4, 6, 2, 5, 2, 5, 6, 4, 6, 6, 5, 6, 6, 5, 6, 6, 2, 2, 4, 5, 4, 5, 7, 6, 6, 6, 6, 5, 5, 6, 6, 2, 5, 6, 5, 8, 6, 6, 5, 6, 5, 6, 6, 6, 6, 8, 6, 5, 6, 3, 5, 3, 4, 5, 3, 6, 5, 5, 5, 5, 4, 5, 5, 2, 3, 5, 2, 8, 5, 5, 5, 5, 5, 5, 4, 5, 4, 6, 5, 5, 5, 4, 2, 4, 6],
        [DrawFont.Superscript] = [5, 3, 4, 6, 6, 8, 7, 2, 3, 3, 4, 6, 3, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 2, 3, 4, 6, 4, 6, 8, 6, 6, 6, 6, 6, 6, 6, 6, 4, 5, 6, 5, 8, 6, 6, 6, 6, 6, 6, 6, 6, 6, 8, 6, 6, 6, 3, 5, 3, 6, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 5, 4, 6, 5, 5, 5, 5, 4, 5, 5, 5, 6, 6, 6, 5, 5, 4, 3, 4, 6],
    };

    /// <summary>Height of the line box in pixels (ascent plus descent at the converted size).</summary>
    public static int LineHeight(DrawFont font) => font switch
    {
        DrawFont.Tiny => 6,
        DrawFont.Small => 9,
        DrawFont.Normal or DrawFont.Condensed or DrawFont.Bold or DrawFont.Superscript => 11,
        DrawFont.Large => 13,
        DrawFont.ExtraLarge => 14,
        DrawFont.Global => 13,
        _ => 11,
    };

    public static int MeasureWidth(string text, DrawFont font)
    {
        if (!Advances.TryGetValue(font, out var table)) table = Advances[DrawFont.Normal];
        var w = 0;
        foreach (var c in text)
            w += c is >= ' ' and <= '~' ? table[c - ' '] : table['?' - ' '];
        return w;
    }
}
