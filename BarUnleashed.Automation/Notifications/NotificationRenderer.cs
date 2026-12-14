// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Notifications;

public sealed record RenderOptions
{
    public string ApplicationName { get; init; } = "barunleashed";
    /// <summary>Device draw priority (1..100). System apps run at 10; the timer screen refuses all draws.</summary>
    public int DrawPriority { get; init; } = 60;
    public DrawFont DefaultFont { get; init; } = DrawFont.Bold;
    public DrawFont TitleFont { get; init; } = DrawFont.Small;
    public DrawFont TextFontWithTitle { get; init; } = DrawFont.Normal;
    /// <summary>Scroll speed in pixels per minute.</summary>
    public int ScrollRate { get; init; } = 1200;
    public int ScrollStartDelayMs { get; init; } = 1000;
    public int ScrollRepeatDelayMs { get; init; } = 1500;
    public BarColor DefaultTextColor { get; init; } = BarColor.White;
    public BarColor DefaultTitleColor { get; init; } = BarColor.Accent;
    public BarColor DefaultBackground { get; init; } = BarColor.Black;
}

public sealed record AssetUpload(string FileName, byte[] Content);

public sealed record RenderPlan(DrawRequest Draw, IReadOnlyList<AssetUpload> Uploads, string? SoundStockPath)
{
    public IReadOnlyList<string> ElementIds => Draw.Elements.Select(e => e.Id).ToList();
}

/// <summary>Lays a notification out on the 72 x 16 front display (and optionally the back display) as draw elements.</summary>
public static class NotificationRenderer
{
    public const string BackgroundId = "bg";
    public const string IconId = "icon";
    public const string TitleId = "title";
    public const string TextId = "text";
    public const string BackId = "back";
    public const string AnimationId = "anim";

    private const int W = DisplayGeometry.FrontWidth;
    private const int H = DisplayGeometry.FrontHeight;

    /// <param name="elementTimeoutSeconds">Device side expiry for every element, so the bar cleans up even if this app dies. 0 = never.</param>
    public static RenderPlan Render(BarNotification n, RenderOptions o, int elementTimeoutSeconds)
    {
        ArgumentNullException.ThrowIfNull(n);
        ArgumentNullException.ThrowIfNull(o);
        var elements = new List<DrawElement>();
        var uploads = new List<AssetUpload>();
        int? timeout = elementTimeoutSeconds;
        var z = 0;

        var bg = BarColor.ParseOr(n.Background, o.DefaultBackground);
        if (bg.A > 0)
        {
            elements.Add(new RectangleElement
            {
                Id = BackgroundId, X = 0, Y = 0, Align = DrawAlign.TopLeft, Display = DisplayTarget.Front,
                Width = W, Height = H, Fill = RectangleFill.Solid, FillColors = [bg.ToDeviceString()],
                BorderWidth = 0, Timeout = timeout, ZIndex = z++,
            });
        }

        if (n.Animation is not null && StockAnimations.Names.Contains(n.Animation))
        {
            elements.Add(new AnimationElement
            {
                Id = AnimationId, X = 0, Y = 0, Align = DrawAlign.TopLeft, Display = DisplayTarget.Front,
                StockPath = StockAnimations.StockPath(n.Animation), Loop = true, Timeout = timeout, ZIndex = z++,
            });
        }

        var title = AsciiText.Fold(n.Title, BarNotification.MaxTitleLength);
        var text = AsciiText.Fold(n.Text, BarNotification.MaxTextLength);
        var hasWords = title.Length > 0 || text.Length > 0;

        var textX = 2;
        if (n.Icon is not null && PixelGlyphs.Exists(n.Icon))
        {
            var color = n.IconColor is not null ? BarColor.ParseOr(n.IconColor, PixelGlyphs.DefaultColor(n.Icon)) : (BarColor?)null;
            var glyph = PixelGlyphs.Render(n.Icon, color);
            var x = hasWords ? 2 : (W - PixelGlyphs.Size) / 2;
            elements.Add(new XpmBitmapElement
            {
                Id = IconId, X = x, Y = (H - PixelGlyphs.Size) / 2, Align = DrawAlign.TopLeft, Display = DisplayTarget.Front,
                Data = XpmEncoder.Encode(glyph), Timeout = timeout, ZIndex = z++,
            });
            textX = 2 + PixelGlyphs.Size + 2;
        }
        else if (n.Image is not null)
        {
            var decoded = PngDecoder.DecodeBase64(n.Image);
            var fitted = hasWords ? ImageScaler.Fit(decoded, H, H) : ImageScaler.Fit(decoded, W, H);
            var png = PngEncoder.Encode(fitted, PngEncoder.ColorMode.Rgba);
            var file = "icon_" + Convert.ToHexStringLower(SHA256.HashData(png))[..16] + ".png";
            uploads.Add(new AssetUpload(file, png));
            var x = hasWords ? 0 : (W - fitted.Width) / 2;
            elements.Add(new ImageElement
            {
                Id = IconId, X = x, Y = (H - fitted.Height) / 2, Align = DrawAlign.TopLeft, Display = DisplayTarget.Front,
                Path = file, Timeout = timeout, ZIndex = z++,
            });
            textX = fitted.Width + 2;
        }

        var area = W - textX - 1;
        var textColor = BarColor.ParseOr(n.Color, o.DefaultTextColor).ToDeviceString();
        if (title.Length > 0 && text.Length > 0)
        {
            elements.Add(Line(TitleId, title, o.TitleFont, BarColor.ParseOr(n.TitleColor, o.DefaultTitleColor).ToDeviceString(),
                textX, 3, area, n.Style, o, timeout, z++, DisplayTarget.Front, centerIfFits: false));
            elements.Add(Line(TextId, text, n.Font ?? o.TextFontWithTitle, textColor,
                textX, 11, area, n.Style, o, timeout, z++, DisplayTarget.Front, centerIfFits: false));
        }
        else if (hasWords)
        {
            var only = text.Length > 0 ? text : title;
            var id = text.Length > 0 ? TextId : TitleId;
            var color = text.Length > 0 ? textColor : BarColor.ParseOr(n.TitleColor ?? n.Color, o.DefaultTextColor).ToDeviceString();
            elements.Add(Line(id, only, n.Font ?? o.DefaultFont, color, textX, H / 2, area, n.Style, o, timeout, z++,
                DisplayTarget.Front, centerIfFits: textX == 2));
        }

        var back = AsciiText.Fold(n.BackText, BarNotification.MaxBackTextLength);
        if (back.Length > 0)
        {
            elements.Add(Line(BackId, back, DrawFont.Normal, BarColor.White.ToDeviceString(), 2, DisplayGeometry.BackHeight / 2,
                DisplayGeometry.BackWidth - 4, n.Style, o, timeout, z++, DisplayTarget.Back, centerIfFits: true));
        }

        string? sound = null;
        if (n.Sound is { } s && s != "none" && BarNotification.IsValidSoundName(s))
            sound = "shared/" + (s.EndsWith(".snd", StringComparison.Ordinal) ? s : s + ".snd");

        var request = new DrawRequest
        {
            ApplicationName = o.ApplicationName,
            Priority = Math.Clamp(o.DrawPriority, 1, 100),
            LedNotificationColor = n.Led is not null && BarColor.TryParse(n.Led, out var led) ? led.ToDeviceString() : null,
            Elements = elements,
        };
        return new RenderPlan(request, uploads, sound);
    }

    public static bool NeedsScroll(string text, DrawFont font, int width) => FontMetrics.MeasureWidth(text, font) > width;

    private static TextElement Line(string id, string text, DrawFont font, string color, int x, int centerY, int area,
        NotificationStyle style, RenderOptions o, int? timeout, int z, DisplayTarget display, bool centerIfFits)
    {
        var tooWide = NeedsScroll(text, font, area);
        var scroll = style == NotificationStyle.Scroll || (style == NotificationStyle.Auto && tooWide);
        var e = new TextElement
        {
            Id = id, Text = text, Font = font, Color = color, Display = display, Timeout = timeout, ZIndex = z,
            X = x, Y = centerY, Align = DrawAlign.MidLeft,
        };
        if (scroll)
        {
            e.Width = area;
            e.ScrollRate = o.ScrollRate;
            e.ScrollStartDelay = o.ScrollStartDelayMs;
            e.ScrollRepeatDelay = o.ScrollRepeatDelayMs;
        }
        else if (tooWide)
        {
            e.Width = area;
        }
        else if (centerIfFits)
        {
            var (dw, _) = DisplayGeometry.SizeOf(display);
            e.X = dw / 2;
            e.Align = DrawAlign.Center;
        }
        return e;
    }
}
