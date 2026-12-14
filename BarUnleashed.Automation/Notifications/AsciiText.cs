// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace BarUnleashed.Automation.Notifications;

/// <summary>The draw API accepts printable ASCII only. This folds common Unicode to the nearest ASCII.</summary>
public static class AsciiText
{
    private static readonly Dictionary<char, string> Map = new()
    {
        ['\u2018'] = "'", ['\u2019'] = "'", ['\u201a'] = "'", ['\u201b'] = "'",
        ['\u201c'] = "\"", ['\u201d'] = "\"", ['\u201e'] = "\"", ['\u00ab'] = "\"", ['\u00bb'] = "\"",
        ['\u2010'] = "-", ['\u2011'] = "-", ['\u2012'] = "-", ['\u2013'] = "-", ['\u2014'] = "-", ['\u2015'] = "-", ['\u2212'] = "-",
        ['\u2026'] = "...", ['\u00a0'] = " ", ['\u2022'] = "*", ['\u00b7'] = "*",
        ['\u00df'] = "ss", ['\u00e6'] = "ae", ['\u00c6'] = "AE", ['\u00f8'] = "o", ['\u00d8'] = "O",
        ['\u0142'] = "l", ['\u0141'] = "L", ['\u00b0'] = "deg", ['\u20ac'] = "EUR", ['\u00a3'] = "GBP",
        ['\u2192'] = "->", ['\u2190'] = "<-", ['\u2713'] = "v", ['\u2714'] = "v", ['\u2717'] = "x", ['\u2718'] = "x",
    };

    public static string Fold(string? input, int maxLength = int.MaxValue)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var sb = new StringBuilder(input.Length);
        var lastWasSpace = false;
        foreach (var ch in input.Normalize(NormalizationForm.FormD))
        {
            if (sb.Length >= maxLength) break;
            if (ch is '\r' or '\n' or '\t')
            {
                if (!lastWasSpace) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            if (ch is >= ' ' and <= '~')
            {
                sb.Append(ch);
                lastWasSpace = ch == ' ';
                continue;
            }
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
            if (char.IsSurrogate(ch) || cat == UnicodeCategory.Control) continue;
            if (Map.TryGetValue(ch, out var rep)) sb.Append(rep);
            else if (char.IsWhiteSpace(ch)) sb.Append(' ');
            else sb.Append('?');
            lastWasSpace = false;
        }
        var s = sb.ToString().Trim();
        return s.Length > maxLength ? s[..maxLength] : s;
    }
}
