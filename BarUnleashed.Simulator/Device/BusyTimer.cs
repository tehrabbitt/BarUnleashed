// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public sealed record BarSettings(string Theme, bool ShowWorkPhaseOnly, bool TriggerSmartHome)
{
    public static BarSettings Default(string slot = "busy") => new(slot == "custom" ? "keep_out" : "busy", false, true);

    public JsonObject ToJson() => new()
    {
        ["theme"] = Theme,
        ["show_work_phase_only"] = ShowWorkPhaseOnly,
        ["trigger_smart_home"] = TriggerSmartHome,
    };
}

public sealed record IntervalSettings(long WorkMs, long RestMs, int Cycles, bool Autostart)
{
    public JsonObject ToJson() => new()
    {
        ["type"] = "INTERVAL",
        ["interval_work_ms"] = WorkMs,
        ["interval_rest_ms"] = RestMs,
        ["interval_work_cycles_count"] = Cycles,
        ["is_autostart_enabled"] = Autostart,
    };

    public int LastIndex => 2 * Cycles - 2;
    public long PhaseLength(int index) => index % 2 == 0 ? WorkMs : RestMs;
}

public sealed record TimerSnapshot(
    string Type,
    string? CardId,
    bool IsPaused,
    long TimeLeftMs,
    int CurrentInterval,
    long IntervalTotalMs,
    long IntervalLeftMs,
    IntervalSettings? Interval,
    BarSettings Bar,
    long TimestampMs)
{
    public static TimerSnapshot NotStarted(long ts, BarSettings? bar = null) =>
        new("NOT_STARTED", null, false, 0, 0, 0, 0, null, bar ?? BarSettings.Default(), ts);

    public bool IsActive => Type != "NOT_STARTED";

    public long? RemainingMs(long nowMs)
    {
        long left;
        switch (Type)
        {
            case "SIMPLE": left = TimeLeftMs; break;
            case "INTERVAL": left = IntervalLeftMs; break;
            default: return null;
        }
        if (!IsPaused) left -= nowMs - TimestampMs;
        return Math.Max(0, left);
    }

    public JsonObject ToJson()
    {
        var s = new JsonObject { ["type"] = Type };
        if (IsActive)
        {
            s["card_id"] = CardId;
            s["is_paused"] = IsPaused;
        }
        if (Type == "SIMPLE") s["time_left_ms"] = TimeLeftMs;
        if (Type == "INTERVAL")
        {
            s["current_interval"] = CurrentInterval;
            s["current_interval_time_total_ms"] = IntervalTotalMs;
            s["current_interval_time_left_ms"] = IntervalLeftMs;
            s["interval_settings"] = Interval!.ToJson();
        }
        s["busy_bar_settings"] = Bar.ToJson();
        return new JsonObject { ["snapshot"] = s, ["snapshot_timestamp_ms"] = TimestampMs };
    }
}

public sealed record TimerProfile(int SortOrder, string Title, string Id, string TimerType, long SimpleTotalMs, IntervalSettings? Interval, BarSettings Bar, long TimestampMs)
{
    public JsonObject ToJson()
    {
        var ts = new JsonObject { ["type"] = TimerType };
        if (TimerType == "SIMPLE") ts["total_time_ms"] = SimpleTotalMs;
        if (TimerType == "INTERVAL") ts = Interval!.ToJson();
        return new JsonObject
        {
            ["sort_order"] = SortOrder,
            ["title"] = Title,
            ["id"] = Id,
            ["timer_settings"] = ts,
            ["busy_bar_settings"] = Bar.ToJson(),
            ["profile_timestamp_ms"] = TimestampMs,
        };
    }

    public TimerSnapshot ToStartSnapshot(long nowMs) => TimerType switch
    {
        "SIMPLE" => new TimerSnapshot("SIMPLE", Id, false, SimpleTotalMs, 0, 0, 0, null, Bar, nowMs),
        "INTERVAL" => new TimerSnapshot("INTERVAL", Id, false, 0, 0, Interval!.WorkMs, Interval.WorkMs, Interval, Bar, nowMs),
        _ => new TimerSnapshot("INFINITE", Id, false, 0, 0, 0, 0, null, Bar, nowMs),
    };
}

public static class TimerRules
{
    public const long Minute = 60_000;
    public const long MaxSimpleMs = 24 * 60 * Minute;
    public const long MinPhaseMs = 5 * Minute;
    public const long MaxPhaseMs = 8 * 60 * Minute;
    public const int MinCycles = 2;
    public const int MaxCycles = 35;
    public const int MaxIntervalIndex = 68;
    public const long MaxFutureMs = 60_000;

    static readonly Regex Uuid = new("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");

    public static bool IsUuid(string? s) => s != null && Uuid.IsMatch(s);

    public static TimerSnapshot? ParseSnapshot(JsonNode? root)
    {
        if (root is not JsonObject o) return null;
        if (o["snapshot"] is not JsonObject s) return null;
        if (!Json.TryLong(o["snapshot_timestamp_ms"], out long ts) || ts < 0) return null;
        string? type = Json.Str(s["type"]);
        BarSettings bar = BarSettings.Default();
        if (s.ContainsKey("busy_bar_settings"))
        {
            var b = ParseBar(s["busy_bar_settings"]);
            if (b == null) return null;
            bar = b;
        }
        if (type == "NOT_STARTED") return TimerSnapshot.NotStarted(ts, bar);
        if (type is not ("INFINITE" or "SIMPLE" or "INTERVAL")) return null;
        string? card = Json.Str(s["card_id"]);
        if (!IsUuid(card)) return null;
        if (!Json.TryBool(s["is_paused"], out bool paused)) return null;
        switch (type)
        {
            case "INFINITE":
                return new TimerSnapshot(type, card, paused, 0, 0, 0, 0, null, bar, ts);
            case "SIMPLE":
                if (!Json.TryLong(s["time_left_ms"], out long left) || left < 0 || left > MaxSimpleMs) return null;
                return new TimerSnapshot(type, card, paused, left, 0, 0, 0, null, bar, ts);
            default:
                if (!Json.TryLong(s["current_interval"], out long idx) || idx < 0 || idx > MaxIntervalIndex) return null;
                if (!Json.TryLong(s["current_interval_time_total_ms"], out long total) || total < 0 || total > MaxPhaseMs) return null;
                if (!Json.TryLong(s["current_interval_time_left_ms"], out long ileft) || ileft < 0 || ileft > total) return null;
                var iset = ParseInterval(s["interval_settings"]);
                if (iset == null) return null;
                return new TimerSnapshot(type, card, paused, 0, (int)idx, total, ileft, iset, bar, ts);
        }
    }

    public static BarSettings? ParseBar(JsonNode? n)
    {
        if (n is not JsonObject b) return null;
        string? theme = Json.Str(b["theme"]);
        if (theme == null || theme.Length == 0 || theme.Length > 64) return null;
        if (!Json.TryBool(b["show_work_phase_only"], out bool swo)) return null;
        if (!Json.TryBool(b["trigger_smart_home"], out bool tsh)) return null;
        return new BarSettings(theme, swo, tsh);
    }

    public static IntervalSettings? ParseInterval(JsonNode? n)
    {
        if (n is not JsonObject i) return null;
        if (i.ContainsKey("type") && Json.Str(i["type"]) != "INTERVAL") return null;
        if (!Json.TryLong(i["interval_work_ms"], out long w) || w < MinPhaseMs || w > MaxPhaseMs) return null;
        if (!Json.TryLong(i["interval_rest_ms"], out long r) || r < MinPhaseMs || r > MaxPhaseMs) return null;
        if (!Json.TryLong(i["interval_work_cycles_count"], out long c) || c < MinCycles || c > MaxCycles) return null;
        if (!Json.TryBool(i["is_autostart_enabled"], out bool a)) return null;
        return new IntervalSettings(w, r, (int)c, a);
    }

    public static TimerProfile? ParseProfile(JsonNode? root, string slot)
    {
        if (root is not JsonObject o) return null;
        if (!Json.TryLong(o["sort_order"], out long sort)) return null;
        string? title = Json.Str(o["title"]);
        if (title == null || Encoding.UTF8.GetByteCount(title) > 128) return null;
        string? id = Json.Str(o["id"]);
        if (!IsUuid(id)) return null;
        if (!Json.TryLong(o["profile_timestamp_ms"], out long ts) || ts < 0) return null;
        if (o["timer_settings"] is not JsonObject t) return null;
        BarSettings bar = BarSettings.Default(slot);
        if (o.ContainsKey("busy_bar_settings"))
        {
            var b = ParseBar(o["busy_bar_settings"]);
            if (b == null) return null;
            bar = b;
        }
        switch (Json.Str(t["type"]))
        {
            case "INFINITE":
                return new TimerProfile((int)sort, title, id!, "INFINITE", 0, null, bar, ts);
            case "SIMPLE":
                if (!Json.TryLong(t["total_time_ms"], out long total) || total < MinPhaseMs || total > MaxSimpleMs) return null;
                return new TimerProfile((int)sort, title, id!, "SIMPLE", total, null, bar, ts);
            case "INTERVAL":
                var iset = ParseInterval(t);
                return iset == null ? null : new TimerProfile((int)sort, title, id!, "INTERVAL", 0, iset, bar, ts);
            default:
                return null;
        }
    }

    /// <summary>Advances a running snapshot to <paramref name="nowMs"/>. Returns null when nothing changed.</summary>
    public static TimerSnapshot? Advance(TimerSnapshot s, long nowMs)
    {
        if (!s.IsActive || s.IsPaused || s.Type == "INFINITE") return null;
        TimerSnapshot cur = s;
        bool changed = false;
        for (int guard = 0; guard < 200; guard++)
        {
            if (cur.Type == "SIMPLE")
            {
                long end = cur.TimestampMs + cur.TimeLeftMs;
                if (nowMs < end) break;
                return TimerSnapshot.NotStarted(end, cur.Bar);
            }
            if (cur.Type != "INTERVAL" || cur.IsPaused) break;
            long phaseEnd = cur.TimestampMs + cur.IntervalLeftMs;
            if (nowMs < phaseEnd) break;
            var iset = cur.Interval!;
            int next = cur.CurrentInterval + 1;
            if (cur.CurrentInterval % 2 == 0 && cur.CurrentInterval >= iset.LastIndex)
                return TimerSnapshot.NotStarted(phaseEnd, cur.Bar);
            if (next > MaxIntervalIndex)
                return TimerSnapshot.NotStarted(phaseEnd, cur.Bar);
            long len = iset.PhaseLength(next);
            cur = cur with
            {
                CurrentInterval = next,
                IntervalTotalMs = len,
                IntervalLeftMs = len,
                IsPaused = !iset.Autostart,
                TimestampMs = phaseEnd,
            };
            changed = true;
        }
        return changed ? cur : null;
    }
}
