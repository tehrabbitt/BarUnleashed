// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BarUnleashed.Automation.Notifications;

namespace BarUnleashed.Automation.Hooks;

/// <summary>Fields of a notification as templates. Null keeps the value from the adapter (or rule) above.</summary>
public sealed record NotificationTemplate
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Text { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public string? TitleColor { get; set; }
    public string? Background { get; set; }
    public string? Priority { get; set; }
    public string? Duration { get; set; }
    public string? Sound { get; set; }
    public string? Led { get; set; }
    public string? BackText { get; set; }
    public string? Style { get; set; }

    public NotificationTemplate Overlay(NotificationTemplate? over) => over is null ? this : new NotificationTemplate
    {
        Id = over.Id ?? Id,
        Title = over.Title ?? Title,
        Text = over.Text ?? Text,
        Icon = over.Icon ?? Icon,
        Color = over.Color ?? Color,
        TitleColor = over.TitleColor ?? TitleColor,
        Background = over.Background ?? Background,
        Priority = over.Priority ?? Priority,
        Duration = over.Duration ?? Duration,
        Sound = over.Sound ?? Sound,
        Led = over.Led ?? Led,
        BackText = over.BackText ?? BackText,
        Style = over.Style ?? Style,
    };
}

/// <summary>
/// A conditional override. <see cref="When"/> maps a path to the expected value: exact text (case insensitive),
/// alternatives "a|b", "*" for present and non-empty, "!" for absent or empty. All entries must match.
/// </summary>
public sealed record WebhookRule
{
    public Dictionary<string, string> When { get; set; } = [];
    public NotificationTemplate? Set { get; set; }
    /// <summary>Accept the request but show nothing.</summary>
    public bool Skip { get; set; }
    /// <summary>Remove the notification whose id the template produces instead of showing one.</summary>
    public bool Dismiss { get; set; }
    /// <summary>Stop at this rule (default). False lets later rules add more overrides.</summary>
    public bool Final { get; set; } = true;

    public bool Matches(TemplateContext ctx)
    {
        foreach (var (path, expected) in When)
        {
            var actual = ctx.ResolveString(path) ?? (ctx.Resolve(path, out _) is JsonNode n && n is not JsonValue ? "[object]" : null);
            var ok = expected switch
            {
                "*" => !string.IsNullOrEmpty(actual),
                "!" => string.IsNullOrEmpty(actual),
                _ => actual is not null && expected.Split('|').Any(e => string.Equals(e.Trim(), actual, StringComparison.OrdinalIgnoreCase)),
            };
            if (!ok) return false;
        }
        return true;
    }
}

public sealed record WebhookAdapterDefinition
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    public NotificationTemplate Template { get; set; } = new();
    public List<WebhookRule> Rules { get; set; } = [];
}

public enum WebhookOutcome { Notify, Dismiss, Skip, Unmapped }

public sealed record WebhookResult(WebhookOutcome Outcome, BarNotification? Notification, string? DismissId, string Adapter, string? Error = null);

/// <summary>Turns webhook payloads into notifications using data driven adapter definitions.</summary>
public sealed class WebhookMapper
{
    private readonly Dictionary<string, WebhookAdapterDefinition> _adapters = new(StringComparer.OrdinalIgnoreCase);

    public WebhookMapper(IEnumerable<WebhookAdapterDefinition>? custom = null, NotificationTemplate? fallback = null)
    {
        foreach (var a in BuiltInWebhookAdapters.All) _adapters[a.Name] = a;
        if (custom is not null)
            foreach (var a in custom)
                if (IsValidName(a.Name)) _adapters[a.Name] = a;
        Fallback = fallback ?? BuiltInWebhookAdapters.DefaultFallback;
    }

    public NotificationTemplate Fallback { get; }

    public IReadOnlyCollection<WebhookAdapterDefinition> Adapters => _adapters.Values;

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 48 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public WebhookResult Map(string hookName, JsonNode? payload, IReadOnlyDictionary<string, string>? headers = null)
    {
        var ctx = new TemplateContext(payload, headers, hookName);
        if (!_adapters.TryGetValue(hookName, out var adapter))
            return Build(Fallback, ctx, "fallback", dismiss: false);

        var template = adapter.Template;
        var dismiss = false;
        foreach (var rule in adapter.Rules)
        {
            if (!rule.Matches(ctx)) continue;
            if (rule.Skip) return new WebhookResult(WebhookOutcome.Skip, null, null, adapter.Name);
            template = template.Overlay(rule.Set);
            dismiss |= rule.Dismiss;
            if (rule.Final) break;
        }
        var result = Build(template, ctx, adapter.Name, dismiss);
        return result.Outcome == WebhookOutcome.Unmapped ? Build(Fallback, ctx, adapter.Name + "+fallback", false) : result;
    }

    private static WebhookResult Build(NotificationTemplate t, TemplateContext ctx, string adapter, bool dismiss)
    {
        var id = SanitizeId(JsonTemplate.Render(t.Id, ctx));
        if (dismiss)
        {
            return id is null
                ? new WebhookResult(WebhookOutcome.Unmapped, null, null, adapter, "The dismiss rule produced no id.")
                : new WebhookResult(WebhookOutcome.Dismiss, null, id, adapter);
        }
        var title = Clean(JsonTemplate.Render(t.Title, ctx), BarNotification.MaxTitleLength);
        var text = Clean(JsonTemplate.Render(t.Text, ctx), BarNotification.MaxTextLength);
        if (title is null && text is null)
            return new WebhookResult(WebhookOutcome.Unmapped, null, null, adapter, "The payload did not produce any text.");

        var icon = JsonTemplate.Render(t.Icon, ctx).Trim();
        var n = new BarNotification
        {
            Id = id,
            Title = title,
            Text = text,
            Icon = PixelGlyphs.Exists(icon) ? icon.ToLowerInvariant() : null,
            Color = ColorOrNull(JsonTemplate.Render(t.Color, ctx)),
            TitleColor = ColorOrNull(JsonTemplate.Render(t.TitleColor, ctx)),
            Background = ColorOrNull(JsonTemplate.Render(t.Background, ctx)),
            Led = ColorOrNull(JsonTemplate.Render(t.Led, ctx)),
            BackText = Clean(JsonTemplate.Render(t.BackText, ctx), BarNotification.MaxBackTextLength),
        };
        if (int.TryParse(JsonTemplate.Render(t.Priority, ctx), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p))
            n.Priority = Math.Clamp(p, 0, 100);
        if (int.TryParse(JsonTemplate.Render(t.Duration, ctx), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
            n.Duration = Math.Clamp(d, 0, BarNotification.MaxDurationSeconds);
        var sound = JsonTemplate.Render(t.Sound, ctx).Trim();
        if (sound.Length > 0 && (sound == "none" || BarNotification.IsValidSoundName(sound))) n.Sound = sound;
        n.Style = JsonTemplate.Render(t.Style, ctx).Trim().ToLowerInvariant() switch
        {
            "scroll" => NotificationStyle.Scroll,
            "static" => NotificationStyle.Static,
            _ => NotificationStyle.Auto,
        };
        return new WebhookResult(WebhookOutcome.Notify, n, null, adapter);
    }

    private static string? Clean(string s, int max)
    {
        s = s.Trim();
        if (s.Length == 0) return null;
        return s.Length > max ? s[..max] : s;
    }

    private static string? ColorOrNull(string s) => BarColor.TryParse(s, out _) ? s.Trim() : null;

    public static string? SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var sb = new StringBuilder();
        foreach (var c in raw.Trim())
        {
            if (sb.Length >= BarNotification.MaxIdLength) break;
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '-' ? c : '-');
        }
        return sb.Length == 0 ? null : sb.ToString();
    }
}
