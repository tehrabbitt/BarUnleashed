// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Timer;

/// <summary>What the UI shows for the timer at one instant.</summary>
public sealed record TimerView
{
    public TimerType Type { get; init; }
    public TimerPhase Phase { get; init; }
    public bool IsActive { get; init; }
    public bool IsPaused { get; init; }
    /// <summary>Null for idle and infinite sessions.</summary>
    public TimeSpan? Remaining { get; init; }
    public TimeSpan? PhaseTotal { get; init; }
    /// <summary>Device clock time at which the current phase ends; null when paused, idle or infinite.</summary>
    public DateTimeOffset? PhaseEndsAt { get; init; }
    /// <summary>0..1 of the current phase elapsed; null when not applicable.</summary>
    public double? Progress { get; init; }
    public int? IntervalIndex { get; init; }
    /// <summary>1 based work cycle, INTERVAL only.</summary>
    public int? WorkCycle { get; init; }
    public int? TotalCycles { get; init; }
    public bool IsLastPhase { get; init; }
    /// <summary>True when the last device snapshot was active but the projection says it has ended.</summary>
    public bool FinishedSinceSnapshot { get; init; }
    public string? CardId { get; init; }
    public BusyBarSettings? BusyBarSettings { get; init; }
    /// <summary>The snapshot advanced to "now"; useful as input for the next command.</summary>
    public BusySnapshotDocument Projected { get; init; } = new();

    /// <summary>"m:ss" or "h:mm:ss", rounded up to whole seconds like a countdown. Empty when there is no remaining time.</summary>
    public string RemainingText => Remaining is { } r ? TimerCountdown.Format(r) : "";
}

public static class TimerCountdown
{
    /// <summary>Computes the view of <paramref name="doc"/> at <paramref name="deviceNowMs"/> (device clock).</summary>
    public static TimerView Compute(BusySnapshotDocument doc, long deviceNowMs)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var p = TimerStateMachine.Project(doc, deviceNowMs);
        var s = p.Snapshot;
        var phase = TimerStateMachine.PhaseOf(s);
        TimeSpan? remaining = null, total = null;
        int? index = null, cycle = null, cycles = null;

        switch (s.Type)
        {
            case TimerType.Simple:
                remaining = TimeSpan.FromMilliseconds(Math.Max(0, s.TimeLeftMs ?? 0));
                break;
            case TimerType.Interval:
                remaining = TimeSpan.FromMilliseconds(Math.Max(0, s.CurrentIntervalTimeLeftMs ?? 0));
                total = TimeSpan.FromMilliseconds(Math.Max(0, s.CurrentIntervalTimeTotalMs ?? 0));
                index = s.CurrentInterval ?? 0;
                cycle = TimerStateMachine.WorkCycleOf(index.Value);
                cycles = s.IntervalSettings?.IntervalWorkCyclesCount;
                break;
        }

        var paused = s.IsActive && s.IsPaused == true;
        DateTimeOffset? endsAt = remaining is { } r && s.IsRunning
            ? DateTimeOffset.FromUnixTimeMilliseconds(p.SnapshotTimestampMs + (long)r.TotalMilliseconds)
            : null;
        double? progress = remaining is { } rr && total is { } tt && tt > TimeSpan.Zero
            ? Math.Clamp(1 - rr / tt, 0, 1)
            : null;

        return new TimerView
        {
            Type = s.Type,
            Phase = phase,
            IsActive = s.IsActive,
            IsPaused = paused,
            Remaining = remaining,
            PhaseTotal = total,
            PhaseEndsAt = endsAt,
            Progress = progress,
            IntervalIndex = index,
            WorkCycle = cycle,
            TotalCycles = cycles,
            IsLastPhase = s.IsActive && TimerStateMachine.IsLastPhase(s),
            FinishedSinceSnapshot = doc.Snapshot.IsActive && !s.IsActive,
            CardId = s.CardId,
            BusyBarSettings = s.BusyBarSettings,
            Projected = p,
        };
    }

    public static TimerView Compute(BusySnapshotDocument doc, IDeviceClock clock) => Compute(doc, clock.NowUnixMs());

    public static string Format(TimeSpan remaining)
    {
        var secs = (long)Math.Ceiling(Math.Max(0, remaining.TotalMilliseconds) / 1000.0);
        var h = secs / 3600;
        var m = secs / 60 % 60;
        var s = secs % 60;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}");
    }
}
