// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace BarUnleashed.Automation.Notifications;

public readonly record struct BarColor(byte R, byte G, byte B, byte A = 255)
{
    public static readonly BarColor White = new(255, 255, 255);
    public static readonly BarColor Black = new(0, 0, 0);
    public static readonly BarColor Transparent = new(0, 0, 0, 0);
    public static readonly BarColor Accent = new(0xFF, 0x5C, 0x16);

    private static readonly Dictionary<string, BarColor> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["white"] = White,
        ["black"] = Black,
        ["transparent"] = Transparent,
        ["red"] = new(0xFC, 0x11, 0x00),
        ["green"] = new(0x00, 0xAC, 0x34),
        ["blue"] = new(0x1E, 0x6B, 0xFF),
        ["orange"] = Accent,
        ["yellow"] = new(0xFF, 0xD0, 0x00),
        ["purple"] = new(0x8A, 0x2B, 0xE2),
        ["cyan"] = new(0x00, 0xC8, 0xE0),
        ["grey"] = new(0x80, 0x80, 0x80),
        ["gray"] = new(0x80, 0x80, 0x80),
    };

    public static IEnumerable<string> Names => Named.Keys;

    public static bool TryParse(string? s, out BarColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (Named.TryGetValue(s, out color)) return true;
        if (s[0] != '#') return false;
        var hex = s.AsSpan(1);
        if (hex.Length is not (6 or 8)) return false;
        if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)) return false;
        color = hex.Length == 6
            ? new BarColor((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : new BarColor((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static BarColor ParseOr(string? s, BarColor fallback) => TryParse(s, out var c) ? c : fallback;

    /// <summary>"#RRGGBBAA" as the draw API expects.</summary>
    public string ToDeviceString() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";

    public override string ToString() => ToDeviceString();
}
