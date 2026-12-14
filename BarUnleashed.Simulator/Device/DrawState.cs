// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public sealed class DrawElement
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required JsonObject Raw { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public string Align { get; init; } = "top_left";
    public string Display { get; init; } = "front";
    public long? ExpiresAtMs { get; set; }
    public int ZIndex { get; set; }
    public long Order { get; set; }
}

public sealed class DrawState
{
    public const int SystemAppPriority = 10;

    public string? AppName { get; set; }
    public int Priority { get; set; }
    public Dictionary<string, DrawElement> Elements { get; } = new(StringComparer.Ordinal);
    public string? LastLedColor { get; set; }
    public long Generation { get; set; }
    long _order;

    public bool Active => AppName != null && Elements.Count > 0;

    public void Clear()
    {
        AppName = null;
        Priority = 0;
        Elements.Clear();
        Generation++;
    }

    public void Merge(string app, int priority, IEnumerable<DrawElement> elements)
    {
        if (AppName != app) Elements.Clear();
        AppName = app;
        Priority = priority;
        foreach (var e in elements)
        {
            e.Order = Elements.TryGetValue(e.Id, out var old) ? old.Order : ++_order;
            Elements[e.Id] = e;
        }
        Generation++;
    }

    public bool Expire(long nowMs)
    {
        var dead = Elements.Values.Where(e => e.ExpiresAtMs is long t && t <= nowMs).Select(e => e.Id).ToList();
        if (dead.Count == 0) return false;
        foreach (var id in dead) Elements.Remove(id);
        if (Elements.Count == 0) AppName = null;
        Generation++;
        return true;
    }

    public IEnumerable<DrawElement> Ordered(string display) =>
        Elements.Values.Where(e => e.Display == display).OrderBy(e => e.ZIndex).ThenBy(e => e.Order);
}

public static class DrawValidator
{
    public static readonly Regex AppName = new("^[a-zA-Z0-9._-]+$");
    static readonly Regex Color = new("^#[0-9A-Fa-f]{8}$");
    static readonly Regex AssetPath = new("^[a-zA-Z0-9._/-]+$");
    static readonly string[] Types = ["text", "image", "animation", "countdown", "rectangle", "xpmbitmap"];
    static readonly string[] Aligns = ["top_left", "top_mid", "top_right", "mid_left", "center", "mid_right", "bottom_left", "bottom_mid", "bottom_right"];
    public static readonly string[] Fonts = ["tiny", "small", "normal", "condensed", "bold", "large", "extra_large", "global", "superscript"];
    static readonly string[] Fills = ["none", "solid", "gradient_h", "gradient_v"];

    public sealed record Request(string AppName, int Priority, string? LedColor, List<DrawElement> Elements);

    public static string? Parse(JsonNode? root, StorageTree storage, long nowMs, out Request? request)
    {
        request = null;
        if (root is not JsonObject o) return "Bad Request";
        var appNode = o["application_name"];
        string? app = Json.Str(appNode);
        if (app == null || app.Length == 0) return "Missing application_name";
        if (app.Length > 63) return "application_name is too long";
        if (!AppName.IsMatch(app)) return "Bad Request";
        int priority = 50;
        if (o.ContainsKey("priority"))
        {
            if (!Json.TryLong(o["priority"], out long p)) return "Bad Request";
            if (p < 1) return "Priority must be >= 1";
            if (p > 100) return "Priority must be <= 100";
            priority = (int)p;
        }
        string? led = null;
        if (o.ContainsKey("led_notification_color"))
        {
            led = Json.Str(o["led_notification_color"]);
            if (led == null || !Color.IsMatch(led)) return "Invalid LED notification color";
        }
        if (o["elements"] is not JsonArray arr) return "Missing or invalid elements array";
        if (arr.Count == 0) return "Elements array is empty";
        if (arr.Count > 100) return "Elements number limit exceeded";
        var list = new List<DrawElement>();
        for (int i = 0; i < arr.Count; i++)
        {
            string? err = ParseElement(arr[i], i, app, storage, nowMs, out var el);
            if (err != null) return err;
            list.Add(el!);
        }
        request = new Request(app, priority, led, list);
        return null;
    }

    static string Missing(int i, string f) => $"elements[{i}].{f} is missing";
    static string Invalid(int i, string f) => $"elements[{i}].{f} value is invalid";

    static string? ParseElement(JsonNode? node, int i, string app, StorageTree storage, long nowMs, out DrawElement? el)
    {
        el = null;
        if (node is not JsonObject e) return $"elements[{i}] is not an object";
        string? id = Json.Str(e["id"]);
        if (!e.ContainsKey("id")) return Missing(i, "id");
        if (id == null || id.Length == 0 || id.Length > 63) return Invalid(i, "id");
        if (!e.ContainsKey("type")) return Missing(i, "type");
        string? type = Json.Str(e["type"]);
        if (type == null || !Types.Contains(type)) return Invalid(i, "type");

        int x = 0, y = 0;
        if (e.ContainsKey("x")) { if (!Json.TryLong(e["x"], out long v) || v < -4096 || v > 4095) return Invalid(i, "x"); x = (int)v; }
        if (e.ContainsKey("y")) { if (!Json.TryLong(e["y"], out long v) || v < -4096 || v > 4095) return Invalid(i, "y"); y = (int)v; }
        string align = "top_left";
        if (e.ContainsKey("align")) { align = Json.Str(e["align"]) ?? ""; if (!Aligns.Contains(align)) return Invalid(i, "align"); }
        string display = "front";
        if (e.ContainsKey("display")) { display = Json.Str(e["display"]) ?? ""; if (display is not ("front" or "back")) return Invalid(i, "display"); }
        if (e.ContainsKey("timeout") && e.ContainsKey("display_until")) return $"elements[{i}].timeout and display_until are mutually exclusive";
        long? expires = null;
        if (e.ContainsKey("timeout"))
        {
            if (!Json.TryLong(e["timeout"], out long t) || t < 0) return Invalid(i, "timeout");
            if (t > 0) expires = nowMs + t * 1000;
        }
        if (e.ContainsKey("display_until"))
        {
            string? du = Json.Str(e["display_until"]);
            if (du == null || !long.TryParse(du, out long s) || s < 0) return Invalid(i, "display_until");
            expires = s * 1000;
        }
        int z = 0;
        if (e.ContainsKey("z_index")) { if (!Json.TryLong(e["z_index"], out long v) || v < 0) return Invalid(i, "z_index"); z = (int)v; }

        string? err = type switch
        {
            "text" => CheckText(e, i),
            "image" => CheckImage(e, i, app, storage, display),
            "animation" => CheckAnimation(e, i, app, storage),
            "countdown" => CheckCountdown(e, i),
            "rectangle" => CheckRectangle(e, i),
            _ => CheckXpm(e, i, display),
        };
        if (err != null) return err;
        el = new DrawElement
        {
            Id = id,
            Type = type,
            Raw = (JsonObject)e.DeepClone(),
            X = x,
            Y = y,
            Align = align,
            Display = display,
            ExpiresAtMs = expires,
            ZIndex = z,
        };
        return null;
    }

    static string? CheckColor(JsonObject e, int i, string field)
    {
        if (!e.ContainsKey(field)) return null;
        string? c = Json.Str(e[field]);
        return c != null && Color.IsMatch(c) ? null : Invalid(i, field);
    }

    static string? CheckPositive(JsonObject e, int i, string field, bool required, long min = 1)
    {
        if (!e.ContainsKey(field)) return required ? Missing(i, field) : null;
        return Json.TryLong(e[field], out long v) && v >= min ? null : Invalid(i, field);
    }

    static string? CheckText(JsonObject e, int i)
    {
        if (!e.ContainsKey("text")) return Missing(i, "text");
        string? text = Json.Str(e["text"]);
        if (text == null || text.Any(ch => ch < 0x20 || ch > 0x7E)) return Invalid(i, "text");
        if (!e.ContainsKey("font")) return Missing(i, "font");
        string? font = Json.Str(e["font"]);
        if (font == null || !Fonts.Contains(font)) return Invalid(i, "font");
        return CheckColor(e, i, "color")
            ?? CheckPositive(e, i, "width", false)
            ?? CheckPositive(e, i, "scroll_rate", false, 0)
            ?? CheckPositive(e, i, "scroll_start_delay", false, 0)
            ?? CheckPositive(e, i, "scroll_repeat_delay", false, 0);
    }

    static string? CheckSource(JsonObject e, int i, string app, StorageTree storage, out StorageNode? file)
    {
        file = null;
        bool hasPath = e.ContainsKey("path"), hasStock = e.ContainsKey("stock_path");
        if (hasPath && hasStock) return $"elements[{i}].path and stock_path are mutually exclusive";
        if (!hasPath && !hasStock) return Missing(i, "path");
        if (hasPath)
        {
            string? p = Json.Str(e["path"]);
            if (p == null || p.Length == 0 || !AssetPath.IsMatch(p) || p.Contains("..")) return Invalid(i, "path");
            file = storage.Find($"/ext/user_assets/{app}/{p.TrimStart('/')}");
            if (file == null || file.IsDir) return $"elements[{i}].path file not found";
        }
        else
        {
            string? sp = Json.Str(e["stock_path"]);
            if (sp == null || sp.Length == 0) return Invalid(i, "stock_path");
        }
        if (e.ContainsKey("opacity") && (!Json.TryLong(e["opacity"], out long op) || op < 0 || op > 100)) return Invalid(i, "opacity");
        return null;
    }

    static string? CheckImage(JsonObject e, int i, string app, StorageTree storage, string display)
    {
        string? err = CheckSource(e, i, app, storage, out var file);
        if (err != null) return err;
        if (file != null && Png.TryReadSize(file.Data, out int w, out int h))
        {
            var (dw, dh) = display == "front" ? (Renderer.FrontW, Renderer.FrontH) : (Renderer.BackW, Renderer.BackH);
            if (w > dw || h > dh) return $"elements[{i}].path image is larger than the display";
        }
        else if (file != null && file.Data.Length >= 8 && file.Data[0] == 0x89 && file.Data[1] == (byte)'P')
        {
            return $"elements[{i}].path image decode failed";
        }
        return null;
    }

    static string? CheckAnimation(JsonObject e, int i, string app, StorageTree storage)
    {
        string? err = CheckSource(e, i, app, storage, out _);
        if (err != null) return err;
        if (e.ContainsKey("loop") && !Json.TryBool(e["loop"], out _)) return Invalid(i, "loop");
        if (e.ContainsKey("await_previous_end") && !Json.TryBool(e["await_previous_end"], out _)) return Invalid(i, "await_previous_end");
        if (e.ContainsKey("section") && Json.Str(e["section"]) == null) return Invalid(i, "section");
        return null;
    }

    static string? CheckCountdown(JsonObject e, int i)
    {
        if (!e.ContainsKey("timestamp")) return Missing(i, "timestamp");
        string? ts = Json.Str(e["timestamp"]);
        if (ts == null || !long.TryParse(ts, out _)) return Invalid(i, "timestamp");
        if (!e.ContainsKey("direction")) return Missing(i, "direction");
        if (Json.Str(e["direction"]) is not ("time_left" or "time_since")) return Invalid(i, "direction");
        if (!e.ContainsKey("show_hours")) return Missing(i, "show_hours");
        if (Json.Str(e["show_hours"]) is not ("when_non_zero" or "always")) return Invalid(i, "show_hours");
        return CheckColor(e, i, "color");
    }

    static string? CheckRectangle(JsonObject e, int i)
    {
        string? err = CheckPositive(e, i, "width", true) ?? CheckPositive(e, i, "height", true)
            ?? CheckPositive(e, i, "radius", false, 0) ?? CheckPositive(e, i, "border_width", false, 0)
            ?? CheckColor(e, i, "border_color");
        if (err != null) return err;
        if (e.ContainsKey("fill") && !Fills.Contains(Json.Str(e["fill"]) ?? "")) return Invalid(i, "fill");
        if (e.ContainsKey("fill_colors"))
        {
            if (e["fill_colors"] is not JsonArray fc || fc.Count < 1 || fc.Count > 2) return Invalid(i, "fill_colors");
            foreach (var c in fc)
                if (Json.Str(c) is not string s || !Color.IsMatch(s)) return Invalid(i, "fill_colors");
        }
        return null;
    }

    static string? CheckXpm(JsonObject e, int i, string display)
    {
        if (!e.ContainsKey("data")) return Missing(i, "data");
        string? data = Json.Str(e["data"]);
        if (data == null) return Invalid(i, "data");
        var img = Xpm.Parse(data);
        if (img == null) return Invalid(i, "data");
        var (dw, dh) = display == "front" ? (Renderer.FrontW, Renderer.FrontH) : (Renderer.BackW, Renderer.BackH);
        if (img.Width > dw || img.Height > dh) return $"elements[{i}].data image is larger than the display";
        if (e.ContainsKey("opacity") && (!Json.TryLong(e["opacity"], out long op) || op < 0 || op > 100)) return Invalid(i, "opacity");
        return null;
    }
}
