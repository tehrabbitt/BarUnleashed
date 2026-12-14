// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Notifications;

[JsonConverter(typeof(JsonStringEnumConverter<NotificationStyle>))]
public enum NotificationStyle
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("static")] Static,
    [JsonStringEnumMemberName("scroll")] Scroll,
}

/// <summary>A message for the bar. Wire format is snake_case JSON (see README).</summary>
public sealed partial record BarNotification
{
    public const int MaxTitleLength = 64;
    public const int MaxTextLength = 256;
    public const int MaxBackTextLength = 256;
    public const int MaxIdLength = 64;
    public const int MaxDurationSeconds = 24 * 3600;
    public const int DefaultPriority = 50;

    /// <summary>Optional key: a new notification with the same id replaces the old one, and DELETE uses it.</summary>
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Text { get; set; }
    /// <summary>Name of a built-in glyph, see <see cref="PixelGlyphs.Names"/>.</summary>
    public string? Icon { get; set; }
    /// <summary>PNG as base64 or a data: URI. Scaled to fit the icon area (or the whole display when there is no text).</summary>
    public string? Image { get; set; }
    /// <summary>Text colour, "#RRGGBB", "#RRGGBBAA" or a simple name.</summary>
    public string? Color { get; set; }
    public string? TitleColor { get; set; }
    /// <summary>Background fill. Default black so the message is readable over any screen; "transparent" draws over the current screen.</summary>
    public string? Background { get; set; }
    public string? IconColor { get; set; }
    public NotificationStyle Style { get; set; } = NotificationStyle.Auto;
    public DrawFont? Font { get; set; }
    /// <summary>Seconds on screen. Null uses the presenter default; 0 keeps it until dismissed or replaced.</summary>
    public int? Duration { get; set; }
    /// <summary>0..100, higher first. Decides the order in the queue only.</summary>
    public int Priority { get; set; } = DefaultPriority;
    /// <summary>Stock sound name on the bar (for example "calendar_event_starts"), or "none".</summary>
    public string? Sound { get; set; }
    /// <summary>Blink the status LED once in this colour when shown.</summary>
    public string? Led { get; set; }
    /// <summary>Stock 72 x 16 animation on the bar (see <see cref="StockAnimations"/>), drawn full screen instead of text.</summary>
    public string? Animation { get; set; }
    /// <summary>Optional text for the small back display that faces the owner.</summary>
    public string? BackText { get; set; }
    /// <summary>Longest time in seconds the message may wait in the queue before it is dropped.</summary>
    public int? Ttl { get; set; }

    [JsonIgnore]
    public bool IsSticky => Duration == 0;

    [GeneratedRegex("^[A-Za-z0-9._:-]{1,64}$")]
    private static partial Regex IdRegex();

    [GeneratedRegex("^[a-z0-9_]{1,48}(\\.snd)?$")]
    private static partial Regex SoundRegex();

    public static bool IsValidId(string? id) => id is not null && IdRegex().IsMatch(id);

    public static bool IsValidSoundName(string? s) => s is not null && SoundRegex().IsMatch(s);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Text) && Icon is null && Image is null && Animation is null)
            errors.Add("one of title, text, icon, image or animation is required.");
        if (Animation is not null && !StockAnimations.Names.Contains(Animation))
            errors.Add($"animation must be one of: {string.Join(", ", StockAnimations.Names)}.");
        if (Id is not null && !IsValidId(Id))
            errors.Add("id must be 1..64 characters of letters, digits, '.', '_', ':' or '-'.");
        if (Title is { Length: > MaxTitleLength }) errors.Add($"title must be at most {MaxTitleLength} characters.");
        if (Text is { Length: > MaxTextLength }) errors.Add($"text must be at most {MaxTextLength} characters.");
        if (BackText is { Length: > MaxBackTextLength }) errors.Add($"back_text must be at most {MaxBackTextLength} characters.");
        if (Icon is not null && !PixelGlyphs.Exists(Icon)) errors.Add($"icon must be one of: {string.Join(", ", PixelGlyphs.Names)}.");
        if (Icon is not null && Image is not null) errors.Add("icon and image are mutually exclusive.");
        if (Image is { Length: > 96 * 1024 }) errors.Add("image is too large.");
        foreach (var (name, value) in new[] { ("color", Color), ("title_color", TitleColor), ("background", Background), ("icon_color", IconColor), ("led", Led) })
            if (value is not null && !BarColor.TryParse(value, out _))
                errors.Add($"{name} must be #RRGGBB, #RRGGBBAA or a colour name.");
        if (Duration is < 0 or > MaxDurationSeconds) errors.Add($"duration must be 0..{MaxDurationSeconds} seconds.");
        if (Priority is < 0 or > 100) errors.Add("priority must be 0..100.");
        if (Ttl is < 1 or > MaxDurationSeconds) errors.Add($"ttl must be 1..{MaxDurationSeconds} seconds.");
        if (Sound is not null && Sound != "none" && !IsValidSoundName(Sound)) errors.Add("sound must be a stock sound name such as calendar_event_starts, or none.");
        if (Font is DrawFont.Unknown) errors.Add("font is not known.");
        return errors;
    }
}

/// <summary>Full screen banners shipped on the bar under /ext/apps_assets/shared/animations (names without the _72x16 suffix).</summary>
public static class StockAnimations
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "back_soon", "booked", "chill_time", "coding", "dnd", "flow", "keep_out", "low_social_battery",
        "lunch", "meeting", "on_air", "on_call",
    };

    public static string StockPath(string name) => $"shared/{name}_72x16.anim";
}
