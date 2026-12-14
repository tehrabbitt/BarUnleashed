// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Timer;

/// <summary>The device's last snapshot is so far ahead of its clock that no acceptable newer timestamp exists yet.</summary>
public sealed class TimerTimestampException(string message) : InvalidOperationException(message);

/// <summary>
/// Produces snapshot documents for timer commands. It does no I/O: send the result with
/// <see cref="Api.ITimerApi.SetSnapshotAsync"/>, or use <see cref="TimerService"/> which also reads back.
/// Timestamps are strictly greater than any snapshot timestamp observed or issued, and never more than
/// <see cref="TimerLimits.MaxFutureMs"/> minus <see cref="FutureSafetyMarginMs"/> ahead of the device clock.
/// </summary>
public sealed class TimerController
{
    private readonly IDeviceClock _clock;
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, long> _simpleTotals = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ProfileSlot, long> _profileStamps = new();
    private long _lastSnapshotMs;

    public TimerController(IDeviceClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Margin kept below the 60 s future limit to absorb clock offset error (1 s resolution of GET /api/time).</summary>
    public long FutureSafetyMarginMs { get; init; } = 5_000;

    /// <summary>Highest snapshot timestamp observed from the device or issued by this controller.</summary>
    public long LastSnapshotTimestampMs { get { lock (_lock) return _lastSnapshotMs; } }

    public IDeviceClock Clock => _clock;

    /// <summary>Record a snapshot read from the device (GET or state stream) so the next one is newer.</summary>
    public void Observe(BusySnapshotDocument deviceSnapshot)
    {
        ArgumentNullException.ThrowIfNull(deviceSnapshot);
        ObserveTimestamp(deviceSnapshot.SnapshotTimestampMs);
    }

    public void ObserveTimestamp(long snapshotTimestampMs)
    {
        lock (_lock) _lastSnapshotMs = Math.Max(_lastSnapshotMs, snapshotTimestampMs);
    }

    /// <summary>Remember the full length of a SIMPLE session (needed for restart phase, the snapshot has no total).</summary>
    public void RememberSimpleTotal(string cardId, TimeSpan total) => _simpleTotals[cardId] = (long)total.TotalMilliseconds;

    /// <summary>Next snapshot timestamp: max(device now, last + 1), checked against the future limit.</summary>
    public long NextTimestamp()
    {
        lock (_lock)
        {
            var now = _clock.NowUnixMs();
            var ts = Math.Max(now, _lastSnapshotMs + 1);
            var limit = now + TimerLimits.MaxFutureMs - FutureSafetyMarginMs;
            if (ts > limit)
                throw new TimerTimestampException(
                    $"The device's last snapshot is stamped {_lastSnapshotMs - now} ms ahead of its clock; a newer snapshot would be rejected. Check the device clock and the clock offset.");
            _lastSnapshotMs = ts;
            return ts;
        }
    }

    public BusySnapshotDocument StartSimple(TimeSpan duration, string? cardId = null, BusyBarSettings? settings = null)
    {
        var ms = (long)duration.TotalMilliseconds;
        if (ms <= 0 || ms > TimerLimits.MaxSnapshotTimeLeftMs)
            throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be greater than 0 and at most 24 h.");
        var id = CardIdOrNew(cardId);
        _simpleTotals[id] = ms;
        return Doc(new TimerSnapshot
        {
            Type = TimerType.Simple,
            CardId = id,
            IsPaused = false,
            TimeLeftMs = ms,
            BusyBarSettings = settings ?? BusyBarSettings.DeviceDefault,
        });
    }

    public BusySnapshotDocument StartInterval(TimerSettings interval, string? cardId = null, BusyBarSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(interval);
        var errors = TimerValidation.ValidateIntervalSettings(interval);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(interval));
        var work = interval.IntervalWorkMs!.Value;
        return Doc(new TimerSnapshot
        {
            Type = TimerType.Interval,
            CardId = CardIdOrNew(cardId),
            IsPaused = false,
            CurrentInterval = 0,
            CurrentIntervalTimeTotalMs = work,
            CurrentIntervalTimeLeftMs = work,
            IntervalSettings = interval with { Type = TimerType.Interval },
            BusyBarSettings = settings ?? BusyBarSettings.DeviceDefault,
        });
    }

    public BusySnapshotDocument StartInfinite(string? cardId = null, BusyBarSettings? settings = null) =>
        Doc(new TimerSnapshot
        {
            Type = TimerType.Infinite,
            CardId = CardIdOrNew(cardId),
            IsPaused = false,
            BusyBarSettings = settings ?? BusyBarSettings.DeviceDefault,
        });

    /// <summary>Starts the session described by a profile, using the profile id as card id and its bar settings.</summary>
    public BusySnapshotDocument StartProfile(BusyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var id = TimerValidation.IsValidCardId(profile.Id) ? profile.Id : null;
        var t = profile.TimerSettings;
        return t.Type switch
        {
            TimerType.Simple => StartSimple(TimeSpan.FromMilliseconds(t.TotalTimeMs ?? (long)TimerLimits.SimpleDefault.TotalMilliseconds), id, profile.BusyBarSettings),
            TimerType.Interval => StartInterval(t, id, profile.BusyBarSettings),
            TimerType.Infinite => StartInfinite(id, profile.BusyBarSettings),
            _ => throw new ArgumentException("Profile timer type is not supported.", nameof(profile)),
        };
    }

    /// <summary>Pauses at the remaining time. If the session has already run out, the result is a stop.</summary>
    public BusySnapshotDocument Pause(BusySnapshotDocument current) => SetPaused(current, true);

    public BusySnapshotDocument Resume(BusySnapshotDocument current) => SetPaused(current, false);

    public BusySnapshotDocument TogglePause(BusySnapshotDocument current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return SetPaused(current, current.Snapshot.IsPaused != true);
    }

    /// <summary>
    /// Moves to the next phase. SIMPLE, INFINITE and the last INTERVAL work phase end the session.
    /// The next phase runs only when autostart is on and the timer was running, otherwise it waits paused at full time.
    /// </summary>
    public BusySnapshotDocument Skip(BusySnapshotDocument current)
    {
        var (ts, s) = Advance(current);
        if (!s.IsActive || s.Type != TimerType.Interval || TimerStateMachine.IsLastPhase(s))
            return StopAt(ts, s.BusyBarSettings ?? current.Snapshot.BusyBarSettings);

        var settings = s.IntervalSettings!;
        var next = (s.CurrentInterval ?? 0) + 1;
        var length = TimerStateMachine.PhaseLengthMs(settings, next);
        var paused = settings.IsAutostartEnabled != true || s.IsPaused == true;
        return new BusySnapshotDocument
        {
            Snapshot = s with { CurrentInterval = next, CurrentIntervalTimeTotalMs = length, CurrentIntervalTimeLeftMs = length, IsPaused = paused },
            SnapshotTimestampMs = ts,
        };
    }

    /// <summary>Resets the remaining time of the current phase to its full length; the paused state is kept.</summary>
    public BusySnapshotDocument RestartPhase(BusySnapshotDocument current, TimeSpan? simpleTotal = null)
    {
        var (ts, s) = Advance(current);
        switch (s.Type)
        {
            case TimerType.Simple:
                long total;
                if (simpleTotal is { } st) total = (long)st.TotalMilliseconds;
                else if (s.CardId is not null && _simpleTotals.TryGetValue(s.CardId, out var known)) total = known;
                else throw new InvalidOperationException("The full length of this SIMPLE session is unknown; pass simpleTotal.");
                return new BusySnapshotDocument { Snapshot = s with { TimeLeftMs = Math.Min(total, TimerLimits.MaxSnapshotTimeLeftMs) }, SnapshotTimestampMs = ts };
            case TimerType.Interval:
                var len = s.CurrentIntervalTimeTotalMs ?? TimerStateMachine.PhaseLengthMs(s.IntervalSettings!, s.CurrentInterval ?? 0);
                return new BusySnapshotDocument { Snapshot = s with { CurrentIntervalTimeLeftMs = len, CurrentIntervalTimeTotalMs = len }, SnapshotTimestampMs = ts };
            case TimerType.Infinite:
                return new BusySnapshotDocument { Snapshot = s, SnapshotTimestampMs = ts };
            default:
                return StopAt(ts, s.BusyBarSettings ?? current.Snapshot.BusyBarSettings);
        }
    }

    /// <summary>Adds time to the current phase (and to its total for INTERVAL), capped at the firmware limits.</summary>
    public BusySnapshotDocument AddTime(BusySnapshotDocument current, TimeSpan extra)
    {
        if (extra <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(extra));
        var (ts, s) = Advance(current);
        var add = (long)extra.TotalMilliseconds;
        return s.Type switch
        {
            TimerType.Simple => new BusySnapshotDocument
            {
                Snapshot = s with { TimeLeftMs = Math.Min((s.TimeLeftMs ?? 0) + add, TimerLimits.MaxSnapshotTimeLeftMs) },
                SnapshotTimestampMs = ts,
            },
            TimerType.Interval => AddInterval(s, add, ts),
            TimerType.Infinite => throw new InvalidOperationException("An INFINITE session has no remaining time."),
            _ => throw new InvalidOperationException("The timer is not running."),
        };
    }

    private static BusySnapshotDocument AddInterval(TimerSnapshot s, long add, long ts)
    {
        var total = Math.Min((s.CurrentIntervalTimeTotalMs ?? 0) + add, TimerLimits.MaxIntervalTimeMs);
        var left = Math.Min((s.CurrentIntervalTimeLeftMs ?? 0) + add, total);
        return new BusySnapshotDocument { Snapshot = s with { CurrentIntervalTimeTotalMs = total, CurrentIntervalTimeLeftMs = left }, SnapshotTimestampMs = ts };
    }

    /// <summary>Stops the timer (type NOT_STARTED), keeping the bar settings of <paramref name="current"/> when given.</summary>
    public BusySnapshotDocument Stop(BusySnapshotDocument? current = null) =>
        StopAt(NextTimestamp(), current?.Snapshot.BusyBarSettings);

    /// <summary>Stamps a profile for writing: max(device now, last known profile timestamp of the slot + 1).</summary>
    public BusyProfile StampProfile(ProfileSlot slot, BusyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = TimerValidation.ValidateProfile(profile);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(profile));
        var now = _clock.NowUnixMs();
        var ts = _profileStamps.AddOrUpdate(slot, _ => now, (_, last) => Math.Max(now, last + 1));
        return profile with { ProfileTimestampMs = ts };
    }

    /// <summary>Record a profile read from the device so the next write for that slot is newer.</summary>
    public void ObserveProfile(ProfileSlot slot, BusyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profileStamps.AddOrUpdate(slot, profile.ProfileTimestampMs, (_, last) => Math.Max(last, profile.ProfileTimestampMs));
    }

    private BusySnapshotDocument SetPaused(BusySnapshotDocument current, bool paused)
    {
        var (ts, s) = Advance(current);
        if (!s.IsActive)
        {
            if (!current.Snapshot.IsActive) throw new InvalidOperationException("The timer is not running.");
            return StopAt(ts, s.BusyBarSettings ?? current.Snapshot.BusyBarSettings);
        }
        return new BusySnapshotDocument { Snapshot = s with { IsPaused = paused }, SnapshotTimestampMs = ts };
    }

    private (long Ts, TimerSnapshot Snapshot) Advance(BusySnapshotDocument current)
    {
        ArgumentNullException.ThrowIfNull(current);
        Observe(current);
        var ts = NextTimestamp();
        var projected = TimerStateMachine.Project(current, ts);
        return (ts, projected.Snapshot);
    }

    private BusySnapshotDocument Doc(TimerSnapshot s) => new() { Snapshot = s, SnapshotTimestampMs = NextTimestamp() };

    private static BusySnapshotDocument StopAt(long ts, BusyBarSettings? settings) => new()
    {
        Snapshot = new TimerSnapshot { Type = TimerType.NotStarted, BusyBarSettings = settings ?? BusyBarSettings.DeviceDefault },
        SnapshotTimestampMs = ts,
    };

    private static string CardIdOrNew(string? cardId)
    {
        if (cardId is null) return TimerValidation.NewCardId();
        return TimerValidation.IsValidCardId(cardId) ? cardId : throw new ArgumentException("card_id must be a 36 character UUID.", nameof(cardId));
    }
}
