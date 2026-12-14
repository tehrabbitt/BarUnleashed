// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Draw;

/// <summary>Body of POST /api/display/draw.</summary>
public sealed record DrawRequest
{
    public required string ApplicationName { get; set; }
    /// <summary>1..100, device default 50.</summary>
    public int? Priority { get; set; }
    /// <summary>"#RRGGBBAA"; blinks the status LED once drawn.</summary>
    public string? LedNotificationColor { get; set; }
    public List<DrawElement> Elements { get; set; } = [];

    /// <summary>Client side validation that mirrors the documented device checks. Returns an empty list when valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!DrawRules.IsValidApplicationName(ApplicationName))
            errors.Add("application_name must match ^[a-zA-Z0-9._-]+$ and be at most 63 characters.");
        if (Priority is < 1 or > 100)
            errors.Add("priority must be 1..100.");
        if (LedNotificationColor is not null && !DrawRules.IsValidColor(LedNotificationColor))
            errors.Add("led_notification_color must be #RRGGBBAA.");
        if (Elements.Count is < 1 or > DrawRules.MaxElements)
            errors.Add($"elements must contain 1..{DrawRules.MaxElements} items.");
        for (var i = 0; i < Elements.Count; i++)
            foreach (var e in Elements[i].Validate())
                errors.Add($"elements[{i}].{e}");
        return errors;
    }
}

/// <summary>Optional JSON body of DELETE /api/display/draw.</summary>
public sealed record DrawClearRequest
{
    public string? ApplicationName { get; set; }
    public List<string>? ElementIds { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextElement), "text")]
[JsonDerivedType(typeof(ImageElement), "image")]
[JsonDerivedType(typeof(AnimationElement), "animation")]
[JsonDerivedType(typeof(CountdownElement), "countdown")]
[JsonDerivedType(typeof(RectangleElement), "rectangle")]
[JsonDerivedType(typeof(XpmBitmapElement), "xpmbitmap")]
public abstract record DrawElement
{
    /// <summary>Reusing an id updates the element in place.</summary>
    public required string Id { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public DrawAlign? Align { get; set; }
    public DisplayTarget? Display { get; set; }
    /// <summary>Seconds, 0 = never. Mutually exclusive with <see cref="DisplayUntil"/>.</summary>
    public int? Timeout { get; set; }
    /// <summary>Unix seconds as a decimal string.</summary>
    public string? DisplayUntil { get; set; }
    public int? ZIndex { get; set; }

    public static string UnixSeconds(DateTimeOffset t) => t.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    internal virtual IEnumerable<string> Validate()
    {
        if (string.IsNullOrEmpty(Id)) yield return "id is required.";
        if (X is < -4096 or > 4095) yield return "x must be -4096..4095.";
        if (Y is < -4096 or > 4095) yield return "y must be -4096..4095.";
        if (Timeout is not null && DisplayUntil is not null) yield return "timeout and display_until are mutually exclusive.";
        if (Timeout is < 0) yield return "timeout must be >= 0.";
        if (ZIndex is < 0) yield return "z_index must be >= 0.";
    }
}

public sealed record TextElement : DrawElement
{
    /// <summary>Printable ASCII only.</summary>
    public required string Text { get; set; }
    public required DrawFont Font { get; set; }
    public string? Color { get; set; }
    public int? Width { get; set; }
    /// <summary>Pixels per minute.</summary>
    public int? ScrollRate { get; set; }
    /// <summary>Milliseconds.</summary>
    public int? ScrollStartDelay { get; set; }
    /// <summary>Milliseconds.</summary>
    public int? ScrollRepeatDelay { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if (!DrawRules.IsPrintableAscii(Text)) yield return "text must be printable ASCII.";
        if (Font == DrawFont.Unknown) yield return "font is required.";
        if (Color is not null && !DrawRules.IsValidColor(Color)) yield return "color must be #RRGGBBAA.";
        if (Width is < 1) yield return "width must be >= 1.";
    }
}

public sealed record ImageElement : DrawElement
{
    /// <summary>Relative to /ext/user_assets/&lt;application_name&gt;/.</summary>
    public string? Path { get; set; }
    /// <summary>"shared/&lt;file&gt;".</summary>
    public string? StockPath { get; set; }
    /// <summary>0..100.</summary>
    public int? Opacity { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if ((Path is null) == (StockPath is null)) yield return "exactly one of path or stock_path is required.";
        if (Opacity is < 0 or > 100) yield return "opacity must be 0..100.";
    }
}

public sealed record AnimationElement : DrawElement
{
    public string? Path { get; set; }
    public string? StockPath { get; set; }
    public bool? Loop { get; set; }
    public bool? AwaitPreviousEnd { get; set; }
    /// <summary>Named frame range; "default" is the whole file.</summary>
    public string? Section { get; set; }
    public int? Opacity { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if ((Path is null) == (StockPath is null)) yield return "exactly one of path or stock_path is required.";
        if (Opacity is < 0 or > 100) yield return "opacity must be 0..100.";
    }
}

public sealed record CountdownElement : DrawElement
{
    /// <summary>Unix seconds as a decimal string.</summary>
    public required string Timestamp { get; set; }
    public required CountdownDirection Direction { get; set; }
    public required ShowHours ShowHours { get; set; }
    public string? Color { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if (!long.TryParse(Timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) yield return "timestamp must be Unix seconds.";
        if (Direction == CountdownDirection.Unknown) yield return "direction is required.";
        if (ShowHours == ShowHours.Unknown) yield return "show_hours is required.";
        if (Color is not null && !DrawRules.IsValidColor(Color)) yield return "color must be #RRGGBBAA.";
    }
}

public sealed record RectangleElement : DrawElement
{
    public required int Width { get; set; }
    public required int Height { get; set; }
    public int? Radius { get; set; }
    public RectangleFill? Fill { get; set; }
    /// <summary>One colour for solid fill, two for gradients.</summary>
    public List<string>? FillColors { get; set; }
    public int? BorderWidth { get; set; }
    public string? BorderColor { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if (Width < 1) yield return "width must be >= 1.";
        if (Height < 1) yield return "height must be >= 1.";
        if (FillColors is { } fc)
        {
            if (fc.Count is < 1 or > 2) yield return "fill_colors must have 1 or 2 colours.";
            if (fc.Any(c => !DrawRules.IsValidColor(c))) yield return "fill_colors must be #RRGGBBAA.";
        }
        if (BorderColor is not null && !DrawRules.IsValidColor(BorderColor)) yield return "border_color must be #RRGGBBAA.";
    }
}

public sealed record XpmBitmapElement : DrawElement
{
    /// <summary>XPM2 text. See <see cref="XpmEncoder"/>.</summary>
    public required string Data { get; set; }
    public int? Opacity { get; set; }

    internal override IEnumerable<string> Validate()
    {
        foreach (var e in base.Validate()) yield return e;
        if (!Data.StartsWith("! XPM2", StringComparison.Ordinal)) yield return "data must start with \"! XPM2\".";
        if (Opacity is < 0 or > 100) yield return "opacity must be 0..100.";
    }
}

public static partial class DrawRules
{
    public const int MaxElements = 100;
    public const int MaxApplicationNameLength = 63;
    public const int MaxXpmColors = 32;
    public const int MaxXpmCharsPerPixel = 4;

    [GeneratedRegex("^[a-zA-Z0-9._-]+$")]
    private static partial Regex AppNameRegex();

    [GeneratedRegex("^#[0-9A-Fa-f]{8}$")]
    private static partial Regex ColorRegex();

    public static bool IsValidApplicationName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MaxApplicationNameLength && AppNameRegex().IsMatch(name);

    public static bool IsValidColor(string? color) => color is not null && ColorRegex().IsMatch(color);

    public static bool IsPrintableAscii(string? text) => text is not null && text.All(c => c is >= ' ' and <= '~');

    public static string Color(byte r, byte g, byte b, byte a = 255) => $"#{r:X2}{g:X2}{b:X2}{a:X2}";
}
