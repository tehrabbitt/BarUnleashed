// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Timer;

public enum TimerPhase { Idle, Work, Rest }

/// <summary>
/// The firmware timer state machine, as pure functions over snapshots.
/// Idle -start-> Work; Work -end-> Idle (INFINITE, SIMPLE, last INTERVAL work phase) or Rest; Rest -end-> Work.
/// </summary>
public static class TimerStateMachine
{
    public static bool IsWorkIndex(int index) => index % 2 == 0;

    /// <summary>Index of the final work phase for N work cycles (indices 0 .. 2N-2).</summary>
    public static int LastIndex(int cycles) => Math.Max(0, 2 * cycles - 2);

    /// <summary>1 based work cycle number of a phase index.</summary>
    public static int WorkCycleOf(int index) => index / 2 + 1;

    public static TimerPhase PhaseOf(TimerSnapshot s) => s.Type switch
    {
        TimerType.Simple or TimerType.Infinite => TimerPhase.Work,
        TimerType.Interval => IsWorkIndex(s.CurrentInterval ?? 0) ? TimerPhase.Work : TimerPhase.Rest,
        _ => TimerPhase.Idle,
    };

    public static long PhaseLengthMs(TimerSettings interval, int index) =>
        IsWorkIndex(index) ? interval.IntervalWorkMs ?? 0 : interval.IntervalRestMs ?? 0;

    public static bool IsLastPhase(TimerSnapshot s) =>
        s.Type != TimerType.Interval || (s.CurrentInterval ?? 0) >= LastIndex(s.IntervalSettings?.IntervalWorkCyclesCount ?? 0);

    /// <summary>
    /// Advances a snapshot to <paramref name="nowMs"/> (device clock) the way the firmware would without new input:
    /// counts down a running timer, moves through interval phases (pausing at full time when autostart is off)
    /// and ends the session after the last phase. Paused, idle and infinite snapshots only get the new timestamp.
    /// </summary>
    public static BusySnapshotDocument Project(BusySnapshotDocument doc, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var s = doc.Snapshot;
        var elapsed = nowMs - doc.SnapshotTimestampMs;
        if (!s.IsRunning || elapsed <= 0 || s.Type == TimerType.Infinite)
            return doc with { SnapshotTimestampMs = Math.Max(nowMs, doc.SnapshotTimestampMs) };

        if (s.Type == TimerType.Simple)
        {
            var left = (s.TimeLeftMs ?? 0) - elapsed;
            return left > 0
                ? new BusySnapshotDocument { Snapshot = s with { TimeLeftMs = left }, SnapshotTimestampMs = nowMs }
                : Ended(s, nowMs);
        }

        if (s.Type != TimerType.Interval || s.IntervalSettings is null)
            return doc with { SnapshotTimestampMs = nowMs };

        var settings = s.IntervalSettings;
        var autostart = settings.IsAutostartEnabled == true;
        var index = s.CurrentInterval ?? 0;
        var phaseLeft = s.CurrentIntervalTimeLeftMs ?? 0;
        var remaining = elapsed;
        var guard = 0;
        while (true)
        {
            if (phaseLeft > remaining)
            {
                return new BusySnapshotDocument
                {
                    Snapshot = s with { CurrentInterval = index, CurrentIntervalTimeLeftMs = phaseLeft - remaining, CurrentIntervalTimeTotalMs = TotalFor(s, settings, index), IsPaused = false },
                    SnapshotTimestampMs = nowMs,
                };
            }
            remaining -= Math.Max(0, phaseLeft);
            if (index >= LastIndex(settings.IntervalWorkCyclesCount ?? 0) || ++guard > TimerLimits.MaxCurrentInterval + 1)
                return Ended(s, nowMs);
            index++;
            var length = PhaseLengthMs(settings, index);
            if (!autostart || length <= 0)
            {
                return new BusySnapshotDocument
                {
                    Snapshot = s with { CurrentInterval = index, CurrentIntervalTimeTotalMs = length, CurrentIntervalTimeLeftMs = length, IsPaused = true },
                    SnapshotTimestampMs = nowMs,
                };
            }
            phaseLeft = length;
        }
    }

    private static long TotalFor(TimerSnapshot s, TimerSettings settings, int index) =>
        index == (s.CurrentInterval ?? 0) && s.CurrentIntervalTimeTotalMs is { } t ? t : PhaseLengthMs(settings, index);

    private static BusySnapshotDocument Ended(TimerSnapshot s, long nowMs) => new()
    {
        Snapshot = new TimerSnapshot { Type = TimerType.NotStarted, BusyBarSettings = s.BusyBarSettings },
        SnapshotTimestampMs = nowMs,
    };
}
