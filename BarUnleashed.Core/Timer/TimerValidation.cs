// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Timer;

/// <summary>Client side checks that mirror the firmware's snapshot and profile validation.</summary>
public static partial class TimerValidation
{
    [GeneratedRegex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$")]
    private static partial Regex UuidRegex();

    public static bool IsValidCardId(string? id) => id is { Length: TimerLimits.CardIdLength } && UuidRegex().IsMatch(id);

    public static string NewCardId() => Guid.NewGuid().ToString("D");

    public static IReadOnlyList<string> ValidateSnapshot(BusySnapshotDocument doc, long? deviceNowMs = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var e = new List<string>();
        var s = doc.Snapshot;
        if (deviceNowMs is { } now && doc.SnapshotTimestampMs > now + TimerLimits.MaxFutureMs)
            e.Add("snapshot_timestamp_ms is more than 60 s ahead of the device clock.");
        if (doc.SnapshotTimestampMs <= 0)
            e.Add("snapshot_timestamp_ms must be a positive Unix millisecond time.");

        switch (s.Type)
        {
            case TimerType.NotStarted:
                break;
            case TimerType.Infinite:
            case TimerType.Simple:
            case TimerType.Interval:
                if (!IsValidCardId(s.CardId)) e.Add("card_id must be a 36 character UUID.");
                if (s.IsPaused is null) e.Add("is_paused is required.");
                break;
            default:
                e.Add("type is unknown.");
                break;
        }

        if (s.Type == TimerType.Simple)
        {
            if (s.TimeLeftMs is not { } left) e.Add("time_left_ms is required.");
            else if (left < 0 || left > TimerLimits.MaxSnapshotTimeLeftMs) e.Add("time_left_ms must be 0..24 h.");
        }

        if (s.Type == TimerType.Interval)
        {
            if (s.CurrentInterval is not { } idx || idx < 0 || idx > TimerLimits.MaxCurrentInterval)
                e.Add($"current_interval must be 0..{TimerLimits.MaxCurrentInterval}.");
            var total = s.CurrentIntervalTimeTotalMs;
            var left = s.CurrentIntervalTimeLeftMs;
            if (total is null || left is null) e.Add("current_interval_time_total_ms and current_interval_time_left_ms are required.");
            else
            {
                if (left < 0 || left > total) e.Add("current_interval_time_left_ms must be 0..total.");
                if (total > TimerLimits.MaxIntervalTimeMs) e.Add("current_interval_time_total_ms must not exceed 8 h.");
            }
            if (s.IntervalSettings is null) e.Add("interval_settings is required.");
            else e.AddRange(ValidateIntervalSettings(s.IntervalSettings));
            if (s.IntervalSettings?.IntervalWorkCyclesCount is { } c && s.CurrentInterval is { } i && i > TimerStateMachine.LastIndex(c))
                e.Add("current_interval is beyond the last phase.");
        }

        if (s.BusyBarSettings is not null) e.AddRange(ValidateBarSettings(s.BusyBarSettings));
        return e;
    }

    public static IReadOnlyList<string> ValidateProfile(BusyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var e = new List<string>();
        if (Encoding.UTF8.GetByteCount(profile.Title ?? "") > TimerLimits.MaxTitleBytes)
            e.Add($"title must be at most {TimerLimits.MaxTitleBytes} bytes.");
        if (!IsValidCardId(profile.Id)) e.Add("id must be a 36 character UUID.");
        e.AddRange(ValidateTimerSettings(profile.TimerSettings));
        e.AddRange(ValidateBarSettings(profile.BusyBarSettings));
        return e;
    }

    public static IReadOnlyList<string> ValidateTimerSettings(TimerSettings? t)
    {
        if (t is null) return ["timer_settings is required."];
        return t.Type switch
        {
            TimerType.Infinite => [],
            TimerType.Simple => t.TotalTimeMs is { } ms && ms >= (long)TimerLimits.SimpleMin.TotalMilliseconds && ms <= (long)TimerLimits.SimpleMax.TotalMilliseconds
                ? []
                : ["total_time_ms must be 5 min..24 h."],
            TimerType.Interval => ValidateIntervalSettings(t),
            _ => ["timer_settings.type must be INFINITE, SIMPLE or INTERVAL."],
        };
    }

    public static IReadOnlyList<string> ValidateIntervalSettings(TimerSettings t)
    {
        var e = new List<string>();
        long min = (long)TimerLimits.IntervalPhaseMin.TotalMilliseconds, max = (long)TimerLimits.IntervalPhaseMax.TotalMilliseconds;
        if (t.Type != TimerType.Interval) e.Add("interval settings type must be INTERVAL.");
        if (t.IntervalWorkMs is not { } w || w < min || w > max) e.Add("interval_work_ms must be 5 min..8 h.");
        if (t.IntervalRestMs is not { } r || r < min || r > max) e.Add("interval_rest_ms must be 5 min..8 h.");
        if (t.IntervalWorkCyclesCount is not { } c || c < TimerLimits.CyclesMin || c > TimerLimits.CyclesMax)
            e.Add($"interval_work_cycles_count must be {TimerLimits.CyclesMin}..{TimerLimits.CyclesMax}.");
        if (t.IsAutostartEnabled is null) e.Add("is_autostart_enabled is required.");
        return e;
    }

    public static IReadOnlyList<string> ValidateBarSettings(BusyBarSettings? b)
    {
        if (b is null) return ["busy_bar_settings is required."];
        if (string.IsNullOrEmpty(b.Theme)) return ["theme must not be empty."];
        return b.Theme.Length > TimerLimits.MaxThemeLength ? [$"theme must be at most {TimerLimits.MaxThemeLength} characters."] : [];
    }
}
