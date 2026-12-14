// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Modules.Automation;
using BarUnleashed.Automation.Notifications;

namespace BarUnleashed.App.Pages.Notifications;

/// <summary>Icon and colour choices shared by the notification composer and the call status rules.</summary>
public static class BarStyleOptions
{
    public static IReadOnlyList<GlyphOption> Glyphs { get; } =
        [new GlyphOption(null, NotificationsStrings.NoIcon, null), .. PixelGlyphs.Names.Order(StringComparer.Ordinal).Select(n => new GlyphOption(n, n, NotificationPreview.Glyph(n)))];

    public static IReadOnlyList<ColorOption> Colors { get; } =
    [
        new("White", "#FFFFFF"), new("Orange", "#FF5C16"), new("Red", "#FC1100"), new("Green", "#00AC34"),
        new("Blue", "#1E6BFF"), new("Yellow", "#FFC800"), new("Cyan", "#00C8FF"),
    ];

    public static GlyphOption Glyph(string? name) => Glyphs.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Glyphs[0];

    public static ColorOption Color(string? hex) =>
        Colors.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase)) ?? (hex is { Length: > 0 } ? new ColorOption(hex, hex) : Colors[0]);
}
