// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static Rgba Parse(string? hex, Rgba fallback)
    {
        if (hex == null || hex.Length != 9 || hex[0] != '#') return fallback;
        try
        {
            return new Rgba(Convert.ToByte(hex.Substring(1, 2), 16), Convert.ToByte(hex.Substring(3, 2), 16),
                Convert.ToByte(hex.Substring(5, 2), 16), Convert.ToByte(hex.Substring(7, 2), 16));
        }
        catch (FormatException) { return fallback; }
    }

    public Rgba WithAlpha(int percent) => this with { A = (byte)(A * Math.Clamp(percent, 0, 100) / 100) };

    public static Rgba Lerp(Rgba a, Rgba b, double t) => new(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t), (byte)(a.A + (b.A - a.A) * t));
}

public sealed class Canvas(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Rgb { get; } = new byte[width * height * 3];

    public void Blend(int x, int y, Rgba c)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || c.A == 0) return;
        int i = (y * Width + x) * 3;
        if (c.A == 255)
        {
            Rgb[i] = c.R; Rgb[i + 1] = c.G; Rgb[i + 2] = c.B;
            return;
        }
        Rgb[i] = (byte)((c.R * c.A + Rgb[i] * (255 - c.A)) / 255);
        Rgb[i + 1] = (byte)((c.G * c.A + Rgb[i + 1] * (255 - c.A)) / 255);
        Rgb[i + 2] = (byte)((c.B * c.A + Rgb[i + 2] * (255 - c.A)) / 255);
    }

    public void Fill(int x, int y, int w, int h, Rgba c)
    {
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                Blend(xx, yy, c);
    }

    public void Outline(int x, int y, int w, int h, int thickness, Rgba c)
    {
        for (int t = 0; t < thickness; t++)
        {
            Fill(x + t, y + t, w - 2 * t, 1, c);
            Fill(x + t, y + h - 1 - t, w - 2 * t, 1, c);
            Fill(x + t, y + t + 1, 1, h - 2 * t - 2, c);
            Fill(x + w - 1 - t, y + t + 1, 1, h - 2 * t - 2, c);
        }
    }

    public void DrawImage(RgbaImage img, int x, int y, int opacity)
    {
        for (int yy = 0; yy < img.Height; yy++)
            for (int xx = 0; xx < img.Width; xx++)
            {
                int i = (yy * img.Width + xx) * 4;
                var c = new Rgba(img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2], img.Pixels[i + 3]).WithAlpha(opacity);
                Blend(x + xx, y + yy, c);
            }
    }

    public byte[] ToBgr()
    {
        var o = new byte[Rgb.Length];
        for (int i = 0; i < Rgb.Length; i += 3)
        {
            o[i] = Rgb[i + 2]; o[i + 1] = Rgb[i + 1]; o[i + 2] = Rgb[i];
        }
        return o;
    }

    public byte[] ToL4()
    {
        var o = new byte[Width * Height / 2];
        for (int p = 0; p < Width * Height; p++)
        {
            int i = p * 3;
            int luma = (Rgb[i] * 30 + Rgb[i + 1] * 59 + Rgb[i + 2] * 11) / 100;
            int g = Math.Clamp((luma + 8) / 17, 0, 15);
            if ((p & 1) == 0) o[p / 2] |= (byte)g;
            else o[p / 2] |= (byte)(g << 4);
        }
        return o;
    }
}

public static class Renderer
{
    public const int FrontW = 72, FrontH = 16, BackW = 160, BackH = 80;

    public static readonly Rgba WorkColor = new(255, 40, 40);
    public static readonly Rgba RestColor = new(40, 220, 90);
    public static readonly Rgba PausedColor = new(255, 170, 0);
    public static readonly Rgba IdleColor = new(170, 170, 170);
    public static readonly Rgba InfoColor = new(60, 140, 255);

    static readonly ConditionalWeakTable<byte[], RgbaImage> ImageCache = new();
    static readonly Regex SizeInName = new(@"_(\d+)x(\d+)");

    /// <summary>Front frame in device byte order (B, G, R), 3456 bytes. Caller holds DeviceState.Sync.</summary>
    public static byte[] RenderFront(DeviceState s) => RenderFrontCanvas(s).ToBgr();

    public static Canvas RenderFrontCanvas(DeviceState s)
    {
        var c = new Canvas(FrontW, FrontH);
        long now = s.NowMs;
        if (s.IsRebooting || s.Mode == "off") return c;

        if (s.Update.IsInstalling)
        {
            PixelFont.Small.Draw(c, 1, 1, "UPDATING", InfoColor);
            string pct = $"{s.Update.ProgressPercent}%";
            PixelFont.Normal.Draw(c, (FrontW - PixelFont.Normal.Measure(pct)) / 2, 6, pct, InfoColor);
            c.Fill(0, 14, FrontW * s.Update.ProgressPercent / 100, 2, InfoColor);
            return c;
        }

        var t = s.Timer;
        bool timerVisible = t.IsActive && !(t.Bar.ShowWorkPhaseOnly && t.Type == "INTERVAL" && t.CurrentInterval % 2 == 1);
        if (timerVisible)
        {
            DrawTimer(c, t, now);
            return c;
        }
        if (s.Draw.Active && s.Draw.Ordered("front").Any())
        {
            DrawElements(c, s, "front", now);
            return c;
        }
        if (s.Mode == "apps")
        {
            string label = s.RunningAppId != null ? s.Apps.FirstOrDefault(a => a.Id == s.RunningAppId)?.Name ?? "APP" : "APPS";
            CenterText(c, PixelFont.Normal, label.ToUpperInvariant(), 4, InfoColor);
            return c;
        }
        if (s.Mode == "settings")
        {
            CenterText(c, PixelFont.Normal, "SETTINGS", 4, InfoColor);
            return c;
        }
        var local = s.LocalNow();
        CenterText(c, PixelFont.Normal, local.ToString("HH:mm"), 4, IdleColor);
        if ((now / 1000) % 2 == 0) c.Fill(FrontW / 2 - 1, 14, 2, 1, IdleColor.WithAlpha(40));
        return c;
    }

    static void CenterText(Canvas c, PixelFont f, string text, int y, Rgba color) =>
        f.Draw(c, (c.Width - f.Measure(text)) / 2, y, text, color);

    public static string FormatDuration(long ms, bool forceHours = false)
    {
        long sec = (ms + 999) / 1000;
        long h = sec / 3600, m = sec / 60 % 60, ss = sec % 60;
        return h > 0 || forceHours ? $"{h}:{m:00}:{ss:00}" : $"{m:00}:{ss:00}";
    }

    static void DrawTimer(Canvas c, TimerSnapshot t, long now)
    {
        bool rest = t.Type == "INTERVAL" && t.CurrentInterval % 2 == 1;
        Rgba color = t.IsPaused ? PausedColor : rest ? RestColor : WorkColor;
        string theme = t.Bar.Theme.Replace('_', ' ').ToUpperInvariant();
        string label = t.Type switch
        {
            "INTERVAL" => $"{(rest ? "REST" : "WORK")} {t.CurrentInterval / 2 + 1}/{t.Interval!.Cycles}",
            _ => theme,
        };
        if (t.IsPaused) label = "II " + label;
        PixelFont.Small.Draw(c, 1, 0, label, color, FrontW - 2);

        if (t.Type == "INFINITE")
        {
            CenterText(c, PixelFont.Normal, "BUSY", 6, color);
            c.Fill(0, 14, FrontW, 2, color.WithAlpha(35));
            return;
        }
        long left = t.RemainingMs(now) ?? 0;
        long total = t.Type == "SIMPLE" ? Math.Max(left, t.TimeLeftMs) : t.IntervalTotalMs;
        CenterText(c, PixelFont.Normal, FormatDuration(left), 6, color);
        c.Fill(0, 14, FrontW, 2, color.WithAlpha(25));
        if (total > 0) c.Fill(0, 14, (int)(FrontW * (total - left) / total), 2, color);
    }

    static void DrawElements(Canvas c, DeviceState s, string display, long now)
    {
        foreach (var e in s.Draw.Ordered(display))
        {
            var o = e.Raw;
            switch (e.Type)
            {
                case "text":
                {
                    var font = Json.Str(o["font"]) is "tiny" or "small" ? PixelFont.Small : PixelFont.Normal;
                    string text = Json.Str(o["text"]) ?? "";
                    int clip = Json.TryLong(o["width"], out long wl) ? (int)wl : int.MaxValue;
                    int w = Math.Min(font.Measure(text), clip);
                    var (x, y) = Anchor(e, w, font.Height);
                    font.Draw(c, x, y, text, Rgba.Parse(Json.Str(o["color"]), new Rgba(255, 255, 255)), clip);
                    break;
                }
                case "countdown":
                {
                    long target = long.TryParse(Json.Str(o["timestamp"]), out long tsv) ? tsv * 1000 : now;
                    long diff = Json.Str(o["direction"]) == "time_since" ? now - target : target - now;
                    string text = FormatDuration(Math.Max(0, diff), Json.Str(o["show_hours"]) == "always");
                    var (x, y) = Anchor(e, PixelFont.Normal.Measure(text), PixelFont.Normal.Height);
                    PixelFont.Normal.Draw(c, x, y, text, Rgba.Parse(Json.Str(o["color"]), new Rgba(255, 255, 255)));
                    break;
                }
                case "rectangle":
                {
                    Json.TryLong(o["width"], out long w);
                    Json.TryLong(o["height"], out long h);
                    var (x, y) = Anchor(e, (int)w, (int)h);
                    string fill = Json.Str(o["fill"]) ?? "none";
                    var colors = (o["fill_colors"] as JsonArray)?.Select(n => Rgba.Parse(Json.Str(n), new Rgba(255, 255, 255))).ToList() ?? [];
                    if (fill != "none" && colors.Count > 0)
                    {
                        var a = colors[0];
                        var b = colors.Count > 1 ? colors[1] : a;
                        for (int yy = 0; yy < h; yy++)
                            for (int xx = 0; xx < w; xx++)
                            {
                                double tt = fill == "gradient_h" ? (w > 1 ? xx / (double)(w - 1) : 0) : fill == "gradient_v" ? (h > 1 ? yy / (double)(h - 1) : 0) : 0;
                                c.Blend(x + xx, y + yy, Rgba.Lerp(a, b, tt));
                            }
                    }
                    long bw = Json.TryLong(o["border_width"], out long bwl) ? bwl : 1;
                    if (bw > 0) c.Outline(x, y, (int)w, (int)h, (int)bw, Rgba.Parse(Json.Str(o["border_color"]), new Rgba(255, 255, 255)));
                    break;
                }
                case "image":
                case "xpmbitmap":
                {
                    RgbaImage? img = e.Type == "xpmbitmap" ? Xpm.Parse(Json.Str(o["data"]) ?? "") : LoadAsset(s, o);
                    int opacity = Json.TryLong(o["opacity"], out long op) ? (int)op : 100;
                    if (img != null)
                    {
                        var (x, y) = Anchor(e, img.Width, img.Height);
                        c.DrawImage(img, x, y, opacity);
                    }
                    else
                    {
                        Placeholder(c, e, o);
                    }
                    break;
                }
                default:
                    Placeholder(c, e, o);
                    break;
            }
        }
    }

    static void Placeholder(Canvas c, DrawElement e, JsonObject o)
    {
        string name = Json.Str(o["path"]) ?? Json.Str(o["stock_path"]) ?? "";
        var m = SizeInName.Match(name);
        int w = m.Success ? int.Parse(m.Groups[1].Value) : 16, h = m.Success ? int.Parse(m.Groups[2].Value) : 16;
        var (x, y) = Anchor(e, w, h);
        c.Outline(x, y, w, h, 1, new Rgba(120, 60, 200));
        string label = Path.GetFileNameWithoutExtension(name);
        label = SizeInName.Replace(label, "").Replace('_', ' ').ToUpperInvariant();
        if (w >= 12 && h >= 7) PixelFont.Small.Draw(c, x + 2, y + (h - 5) / 2, label, new Rgba(200, 160, 255), w - 4);
    }

    static RgbaImage? LoadAsset(DeviceState s, JsonObject o)
    {
        string? p = Json.Str(o["path"]);
        if (p == null || s.Draw.AppName == null) return null;
        var node = s.Storage.Find($"/ext/user_assets/{s.Draw.AppName}/{p.TrimStart('/')}");
        if (node == null || node.IsDir) return null;
        if (ImageCache.TryGetValue(node.Data, out var cached)) return cached;
        var img = Png.Decode(node.Data);
        if (img != null) ImageCache.AddOrUpdate(node.Data, img);
        return img;
    }

    static (int x, int y) Anchor(DrawElement e, int w, int h)
    {
        int x = e.X, y = e.Y;
        if (e.Align.EndsWith("_mid") || e.Align == "center") x -= w / 2;
        else if (e.Align.EndsWith("_right")) x -= w;
        if (e.Align.StartsWith("mid_") || e.Align == "center") y -= h / 2;
        else if (e.Align.StartsWith("bottom_")) y -= h;
        return (x, y);
    }

    /// <summary>Back frame as 4 bit grey, two pixels per byte, low nibble first, 6400 bytes.</summary>
    public static byte[] RenderBack(DeviceState s)
    {
        var c = new Canvas(BackW, BackH);
        if (s.IsRebooting) return c.ToL4();
        var white = new Rgba(255, 255, 255);
        var grey = new Rgba(150, 150, 150);
        var f = PixelFont.Normal;
        long now = s.NowMs;
        f.Draw(c, 2, 2, s.Name.ToUpperInvariant(), white, BackW - 4);
        var local = s.LocalNow();
        f.Draw(c, 2, 12, $"{local:HH:mm:ss} {s.TimeZone.Abbr}", grey);
        var t = s.Timer;
        string timer = t.Type switch
        {
            "NOT_STARTED" => "TIMER IDLE",
            "INFINITE" => t.IsPaused ? "BUSY PAUSED" : "BUSY",
            "SIMPLE" => $"{(t.IsPaused ? "PAUSED" : "BUSY")} {FormatDuration(t.RemainingMs(now) ?? 0)}",
            _ => $"{(t.CurrentInterval % 2 == 0 ? "WORK" : "REST")} {FormatDuration(t.RemainingMs(now) ?? 0)}{(t.IsPaused ? " II" : "")}",
        };
        f.Draw(c, 2, 26, timer, white);
        f.Draw(c, 2, 40, $"BAT {s.Power.Charge}% {s.Power.State.ToUpperInvariant()}", grey);
        f.Draw(c, 2, 50, s.Wifi.State == "connected" ? $"WIFI {s.Wifi.Ssid}".ToUpperInvariant() : "WIFI OFF", grey, BackW - 4);
        f.Draw(c, 2, 60, $"MODE {s.Mode.ToUpperInvariant()}", grey);
        if (s.Draw.Active) DrawElements(c, s, "back", now);
        c.Outline(0, 0, BackW, BackH, 1, new Rgba(60, 60, 60));
        return c.ToL4();
    }
}
