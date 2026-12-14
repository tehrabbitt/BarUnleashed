// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using BarUnleashed.Core.Json;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;

namespace BarUnleashed.Core.Tests;

public class TimerControllerTests
{
    private const long T0 = 1_700_000_000_000;
    private const string Card = "00000000-0000-4000-8000-0000000000aa";
    private static readonly long Min = 60_000;

    private static (TimerController C, FixedClock Clock) Make(long now = T0) { var clk = new FixedClock(now); return (new TimerController(clk), clk); }

    private static TimerSettings Interval(bool autostart = false, int cycles = 3) =>
        TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), cycles, autostart);

    [Fact]
    public void Start_simple_produces_valid_running_snapshot()
    {
        var (c, _) = Make();
        var d = c.StartSimple(TimeSpan.FromMinutes(25), Card);
        Assert.Equal(TimerType.Simple, d.Snapshot.Type);
        Assert.Equal(25 * Min, d.Snapshot.TimeLeftMs);
        Assert.False(d.Snapshot.IsPaused);
        Assert.Equal(Card, d.Snapshot.CardId);
        Assert.Equal(T0, d.SnapshotTimestampMs);
        Assert.NotNull(d.Snapshot.BusyBarSettings);
        Assert.Empty(TimerValidation.ValidateSnapshot(d, T0));
    }

    [Fact]
    public void Start_simple_wire_json_matches_spec_shape()
    {
        var (c, _) = Make();
        var d = c.StartSimple(TimeSpan.FromMinutes(25), Card);
        Assert.Equal(
            $$$"""{"snapshot":{"type":"SIMPLE","card_id":"{{{Card}}}","is_paused":false,"time_left_ms":1500000,"busy_bar_settings":{"theme":"busy","show_work_phase_only":false,"trigger_smart_home":true}},"snapshot_timestamp_ms":{{{T0}}}}""",
            JsonSerializer.Serialize(d, BusyBarJsonContext.Default.BusySnapshotDocument));
    }

    [Fact]
    public void Start_generates_uuid_card_id_when_none_given()
    {
        var (c, _) = Make();
        var d = c.StartInfinite();
        Assert.True(TimerValidation.IsValidCardId(d.Snapshot.CardId));
        Assert.Equal(TimerType.Infinite, d.Snapshot.Type);
        Assert.False(d.Snapshot.IsPaused);
    }

    [Fact]
    public void Start_interval_begins_at_work_phase_zero()
    {
        var (c, _) = Make();
        var d = c.StartInterval(Interval(), Card);
        var s = d.Snapshot;
        Assert.Equal(0, s.CurrentInterval);
        Assert.Equal(25 * Min, s.CurrentIntervalTimeTotalMs);
        Assert.Equal(25 * Min, s.CurrentIntervalTimeLeftMs);
        Assert.Equal(TimerType.Interval, s.IntervalSettings!.Type);
        Assert.Empty(TimerValidation.ValidateSnapshot(d, T0));
    }

    [Fact]
    public void Start_interval_rejects_invalid_settings()
    {
        var (c, _) = Make();
        Assert.Throws<ArgumentException>(() => c.StartInterval(TimerSettings.Interval(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), 3, false)));
        Assert.Throws<ArgumentException>(() => c.StartInterval(TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), 1, false)));
        Assert.Throws<ArgumentException>(() => c.StartInterval(TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromHours(9), 3, false)));
    }

    [Fact]
    public void Start_profile_uses_profile_id_and_settings()
    {
        var (c, _) = Make();
        var p = new BusyProfile
        {
            Id = Card,
            Title = "Focus",
            TimerSettings = TimerSettings.Simple(TimeSpan.FromMinutes(45)),
            BusyBarSettings = new BusyBarSettings { Theme = "coding", TriggerSmartHome = false },
        };
        var d = c.StartProfile(p);
        Assert.Equal(Card, d.Snapshot.CardId);
        Assert.Equal(45 * Min, d.Snapshot.TimeLeftMs);
        Assert.Equal("coding", d.Snapshot.BusyBarSettings!.Theme);
    }

    [Fact]
    public void Pause_records_remaining_time_at_new_timestamp()
    {
        var (c, clk) = Make();
        var start = c.StartSimple(TimeSpan.FromMinutes(25), Card);
        clk.Advance(10 * Min);
        var paused = c.Pause(start);
        Assert.True(paused.Snapshot.IsPaused);
        Assert.Equal(15 * Min, paused.Snapshot.TimeLeftMs);
        Assert.Equal(T0 + 10 * Min, paused.SnapshotTimestampMs);
    }

    [Fact]
    public void Resume_keeps_remaining_time_of_paused_snapshot()
    {
        var (c, clk) = Make();
        var start = c.StartSimple(TimeSpan.FromMinutes(25), Card);
        clk.Advance(5 * Min);
        var paused = c.Pause(start);
        clk.Advance(60 * Min);
        var resumed = c.Resume(paused);
        Assert.False(resumed.Snapshot.IsPaused);
        Assert.Equal(20 * Min, resumed.Snapshot.TimeLeftMs);
        Assert.True(resumed.SnapshotTimestampMs > paused.SnapshotTimestampMs);
    }

    [Fact]
    public void Toggle_pause_flips_state()
    {
        var (c, _) = Make();
        var d = c.StartInfinite(Card);
        var p = c.TogglePause(d);
        Assert.True(p.Snapshot.IsPaused);
        Assert.False(c.TogglePause(p).Snapshot.IsPaused);
    }

    [Fact]
    public void Pause_interval_keeps_phase_and_left()
    {
        var (c, clk) = Make();
        var d = c.StartInterval(Interval(), Card);
        clk.Advance(5 * Min);
        var p = c.Pause(d);
        Assert.Equal(0, p.Snapshot.CurrentInterval);
        Assert.Equal(20 * Min, p.Snapshot.CurrentIntervalTimeLeftMs);
        Assert.Equal(25 * Min, p.Snapshot.CurrentIntervalTimeTotalMs);
    }

    [Fact]
    public void Pause_after_session_ran_out_becomes_stop()
    {
        var (c, clk) = Make();
        var d = c.StartSimple(TimeSpan.FromMinutes(5), Card);
        clk.Advance(6 * Min);
        Assert.Equal(TimerType.NotStarted, c.Pause(d).Snapshot.Type);
    }

    [Fact]
    public void Pause_idle_timer_throws()
    {
        var (c, _) = Make();
        Assert.Throws<InvalidOperationException>(() => c.Pause(new BusySnapshotDocument { Snapshot = TimerSnapshot.NotStarted, SnapshotTimestampMs = T0 - 1 }));
    }

    [Fact]
    public void Skip_work_to_rest_without_autostart_waits_paused_at_full_rest()
    {
        var (c, clk) = Make();
        var d = c.StartInterval(Interval(autostart: false), Card);
        clk.Advance(Min);
        var s = c.Skip(d).Snapshot;
        Assert.Equal(1, s.CurrentInterval);
        Assert.Equal(5 * Min, s.CurrentIntervalTimeTotalMs);
        Assert.Equal(5 * Min, s.CurrentIntervalTimeLeftMs);
        Assert.True(s.IsPaused);
    }

    [Fact]
    public void Skip_with_autostart_keeps_running()
    {
        var (c, _) = Make();
        var s = c.Skip(c.StartInterval(Interval(autostart: true), Card)).Snapshot;
        Assert.Equal(1, s.CurrentInterval);
        Assert.False(s.IsPaused);
    }

    [Fact]
    public void Skip_rest_to_next_work()
    {
        var (c, _) = Make();
        var rest = c.Skip(c.StartInterval(Interval(autostart: true), Card));
        var work = c.Skip(rest).Snapshot;
        Assert.Equal(2, work.CurrentInterval);
        Assert.Equal(25 * Min, work.CurrentIntervalTimeLeftMs);
    }

    [Fact]
    public void Skip_last_work_phase_stops()
    {
        var (c, _) = Make();
        var d = c.StartInterval(Interval(autostart: true, cycles: 2), Card);
        d = c.Skip(d);
        d = c.Skip(d);
        Assert.Equal(2, d.Snapshot.CurrentInterval);
        var end = c.Skip(d);
        Assert.Equal(TimerType.NotStarted, end.Snapshot.Type);
    }

    [Fact]
    public void Skip_simple_and_infinite_end_the_session()
    {
        var (c, _) = Make();
        Assert.Equal(TimerType.NotStarted, c.Skip(c.StartSimple(TimeSpan.FromMinutes(10), Card)).Snapshot.Type);
        Assert.Equal(TimerType.NotStarted, c.Skip(c.StartInfinite(Card)).Snapshot.Type);
    }

    [Fact]
    public void Restart_phase_interval_resets_left_to_total()
    {
        var (c, clk) = Make();
        var d = c.StartInterval(Interval(), Card);
        clk.Advance(7 * Min);
        var r = c.RestartPhase(d).Snapshot;
        Assert.Equal(25 * Min, r.CurrentIntervalTimeLeftMs);
        Assert.Equal(0, r.CurrentInterval);
        Assert.False(r.IsPaused);
    }

    [Fact]
    public void Restart_phase_simple_uses_remembered_total()
    {
        var (c, clk) = Make();
        var d = c.StartSimple(TimeSpan.FromMinutes(30), Card);
        clk.Advance(10 * Min);
        Assert.Equal(30 * Min, c.RestartPhase(d).Snapshot.TimeLeftMs);
    }

    [Fact]
    public void Restart_phase_simple_unknown_total_requires_parameter()
    {
        var (c, _) = Make();
        var foreign = new BusySnapshotDocument
        {
            Snapshot = new TimerSnapshot { Type = TimerType.Simple, CardId = Card, IsPaused = false, TimeLeftMs = 5 * Min },
            SnapshotTimestampMs = T0 - 1000,
        };
        Assert.Throws<InvalidOperationException>(() => c.RestartPhase(foreign));
        Assert.Equal(20 * Min, c.RestartPhase(foreign, TimeSpan.FromMinutes(20)).Snapshot.TimeLeftMs);
    }

    [Fact]
    public void Add_time_extends_and_caps()
    {
        var (c, clk) = Make();
        var start = c.StartSimple(TimeSpan.FromMinutes(10), Card);
        clk.Advance(Min);
        Assert.Equal(14 * Min, c.AddTime(start, TimeSpan.FromMinutes(5)).Snapshot.TimeLeftMs);
        var bigStart = c.StartSimple(TimeSpan.FromHours(23), Card);
        clk.Advance(Min);
        Assert.Equal(TimerLimits.MaxSnapshotTimeLeftMs, c.AddTime(bigStart, TimeSpan.FromHours(5)).Snapshot.TimeLeftMs);
        (c, clk) = Make();
        var iStart = c.StartInterval(Interval(), Card);
        clk.Advance(Min);
        var i = c.AddTime(iStart, TimeSpan.FromMinutes(5)).Snapshot;
        Assert.Equal(30 * Min, i.CurrentIntervalTimeTotalMs);
        Assert.Equal(29 * Min, i.CurrentIntervalTimeLeftMs);
        Assert.Throws<InvalidOperationException>(() => c.AddTime(c.StartInfinite(Card), TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Stop_writes_not_started_and_keeps_bar_settings()
    {
        var (c, _) = Make();
        var d = c.StartSimple(TimeSpan.FromMinutes(10), Card, new BusyBarSettings { Theme = "on_air" });
        var s = c.Stop(d);
        Assert.Equal(TimerType.NotStarted, s.Snapshot.Type);
        Assert.Null(s.Snapshot.CardId);
        Assert.Null(s.Snapshot.IsPaused);
        Assert.Equal("on_air", s.Snapshot.BusyBarSettings!.Theme);
        Assert.True(s.SnapshotTimestampMs > d.SnapshotTimestampMs);
    }

    [Fact]
    public void Timestamps_strictly_increase_even_within_the_same_millisecond()
    {
        var (c, _) = Make();
        var a = c.StartInfinite(Card);
        var b = c.Pause(a);
        var d = c.Resume(b);
        Assert.Equal(T0, a.SnapshotTimestampMs);
        Assert.Equal(T0 + 1, b.SnapshotTimestampMs);
        Assert.Equal(T0 + 2, d.SnapshotTimestampMs);
    }

    [Fact]
    public void Timestamp_is_newer_than_observed_device_snapshot_from_slightly_ahead_clock()
    {
        var (c, _) = Make();
        c.Observe(new BusySnapshotDocument { Snapshot = TimerSnapshot.NotStarted, SnapshotTimestampMs = T0 + 20_000 });
        var d = c.StartInfinite(Card);
        Assert.Equal(T0 + 20_001, d.SnapshotTimestampMs);
        Assert.Empty(TimerValidation.ValidateSnapshot(d, T0));
    }

    [Fact]
    public void Timestamp_that_would_exceed_future_limit_throws()
    {
        var (c, _) = Make();
        c.ObserveTimestamp(T0 + 59_000);
        Assert.Throws<TimerTimestampException>(() => c.StartInfinite(Card));
    }

    [Fact]
    public void Timestamp_at_edge_of_safety_margin_is_allowed()
    {
        var clk = new FixedClock(T0);
        var c = new TimerController(clk) { FutureSafetyMarginMs = 0 };
        c.ObserveTimestamp(T0 + TimerLimits.MaxFutureMs - 1);
        Assert.Equal(T0 + TimerLimits.MaxFutureMs, c.StartInfinite(Card).SnapshotTimestampMs);
        Assert.Throws<TimerTimestampException>(() => c.StartInfinite(Card));
    }

    [Fact]
    public void Old_device_timestamp_does_not_move_stamp_backwards()
    {
        var (c, _) = Make();
        c.ObserveTimestamp(T0 - 500_000);
        Assert.Equal(T0, c.StartInfinite(Card).SnapshotTimestampMs);
    }

    [Fact]
    public void Commands_use_device_clock_not_pc_clock()
    {
        var time = new ManualTime(DateTimeOffset.FromUnixTimeMilliseconds(T0));
        var clock = new DeviceClock(time) { Offset = TimeSpan.FromSeconds(-30) };
        var c = new TimerController(clock);
        Assert.Equal(T0 - 30_000, c.StartInfinite(Card).SnapshotTimestampMs);
    }

    [Fact]
    public void Stamp_profile_uses_now_or_last_plus_one()
    {
        var (c, _) = Make();
        var p = new BusyProfile { Id = Card, Title = "P", TimerSettings = TimerSettings.Infinite() };
        Assert.Equal(T0, c.StampProfile(ProfileSlot.Busy, p).ProfileTimestampMs);
        Assert.Equal(T0 + 1, c.StampProfile(ProfileSlot.Busy, p).ProfileTimestampMs);
        c.ObserveProfile(ProfileSlot.Custom, p with { ProfileTimestampMs = T0 + 100 });
        Assert.Equal(T0 + 101, c.StampProfile(ProfileSlot.Custom, p).ProfileTimestampMs);
    }

    [Fact]
    public void Stamp_profile_validates()
    {
        var (c, _) = Make();
        var bad = new BusyProfile { Id = "nope", Title = new string('x', 200), TimerSettings = TimerSettings.Simple(TimeSpan.FromMinutes(1)) };
        var ex = Assert.Throws<ArgumentException>(() => c.StampProfile(ProfileSlot.Busy, bad));
        Assert.Contains("title", ex.Message);
    }
}

public class TimerStateMachineTests
{
    private const long T0 = 1_700_000_000_000;
    private const long Min = 60_000;

    private static BusySnapshotDocument IntervalDoc(int index, long left, bool paused, bool autostart, int cycles = 3) => new()
    {
        Snapshot = new TimerSnapshot
        {
            Type = TimerType.Interval,
            CardId = "00000000-0000-4000-8000-0000000000aa",
            IsPaused = paused,
            CurrentInterval = index,
            CurrentIntervalTimeTotalMs = index % 2 == 0 ? 25 * Min : 5 * Min,
            CurrentIntervalTimeLeftMs = left,
            IntervalSettings = TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), cycles, autostart),
        },
        SnapshotTimestampMs = T0,
    };

    [Theory]
    [InlineData(0, TimerPhase.Work)]
    [InlineData(1, TimerPhase.Rest)]
    [InlineData(4, TimerPhase.Work)]
    public void Phase_of_interval_index(int index, TimerPhase expected) =>
        Assert.Equal(expected, TimerStateMachine.PhaseOf(IntervalDoc(index, Min, false, false).Snapshot));

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(35, 68)]
    public void Last_index_for_cycles(int cycles, int last) => Assert.Equal(last, TimerStateMachine.LastIndex(cycles));

    [Fact]
    public void Projection_counts_down_running_simple()
    {
        var d = new BusySnapshotDocument { Snapshot = new TimerSnapshot { Type = TimerType.Simple, IsPaused = false, TimeLeftMs = 10 * Min }, SnapshotTimestampMs = T0 };
        var p = TimerStateMachine.Project(d, T0 + 4 * Min);
        Assert.Equal(6 * Min, p.Snapshot.TimeLeftMs);
        Assert.Equal(TimerType.NotStarted, TimerStateMachine.Project(d, T0 + 10 * Min).Snapshot.Type);
    }

    [Fact]
    public void Projection_leaves_paused_snapshot_alone()
    {
        var d = IntervalDoc(0, 3 * Min, paused: true, autostart: true);
        var p = TimerStateMachine.Project(d, T0 + 60 * Min);
        Assert.Equal(3 * Min, p.Snapshot.CurrentIntervalTimeLeftMs);
        Assert.Equal(0, p.Snapshot.CurrentInterval);
    }

    [Fact]
    public void Projection_without_autostart_stops_at_next_phase_full_time()
    {
        var p = TimerStateMachine.Project(IntervalDoc(0, 2 * Min, false, autostart: false), T0 + 10 * Min).Snapshot;
        Assert.Equal(1, p.CurrentInterval);
        Assert.True(p.IsPaused);
        Assert.Equal(5 * Min, p.CurrentIntervalTimeLeftMs);
    }

    [Fact]
    public void Projection_with_autostart_rolls_through_phases()
    {
        var p = TimerStateMachine.Project(IntervalDoc(0, 2 * Min, false, autostart: true), T0 + 2 * Min + 5 * Min + 10 * Min).Snapshot;
        Assert.Equal(2, p.CurrentInterval);
        Assert.False(p.IsPaused);
        Assert.Equal(15 * Min, p.CurrentIntervalTimeLeftMs);
    }

    [Fact]
    public void Projection_ends_after_last_work_phase()
    {
        var p = TimerStateMachine.Project(IntervalDoc(4, Min, false, autostart: true, cycles: 3), T0 + 2 * Min);
        Assert.Equal(TimerType.NotStarted, p.Snapshot.Type);
    }

    [Fact]
    public void Countdown_view_for_running_interval()
    {
        var v = TimerCountdown.Compute(IntervalDoc(2, 10 * Min, false, false), T0 + 90_500);
        Assert.Equal(TimerPhase.Work, v.Phase);
        Assert.Equal(2, v.WorkCycle);
        Assert.Equal(3, v.TotalCycles);
        Assert.Equal(TimeSpan.FromMilliseconds(10 * Min - 90_500), v.Remaining);
        Assert.Equal("8:30", v.RemainingText);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(T0 + 10 * Min), v.PhaseEndsAt);
        Assert.InRange(v.Progress!.Value, 0.65, 0.67);
        Assert.False(v.IsLastPhase);
    }

    [Fact]
    public void Countdown_view_for_paused_and_idle()
    {
        var paused = TimerCountdown.Compute(IntervalDoc(1, 2 * Min, true, false), T0 + 60 * Min);
        Assert.True(paused.IsPaused);
        Assert.Null(paused.PhaseEndsAt);
        Assert.Equal(TimerPhase.Rest, paused.Phase);
        var idle = TimerCountdown.Compute(new BusySnapshotDocument(), T0);
        Assert.False(idle.IsActive);
        Assert.Equal(TimerPhase.Idle, idle.Phase);
        Assert.Null(idle.Remaining);
        Assert.Equal("", idle.RemainingText);
    }

    [Fact]
    public void Countdown_view_reports_finished_since_snapshot()
    {
        var d = new BusySnapshotDocument { Snapshot = new TimerSnapshot { Type = TimerType.Simple, IsPaused = false, TimeLeftMs = Min }, SnapshotTimestampMs = T0 };
        Assert.True(TimerCountdown.Compute(d, T0 + 2 * Min).FinishedSinceSnapshot);
    }

    [Fact]
    public void Infinite_has_no_remaining_time()
    {
        var d = new BusySnapshotDocument { Snapshot = new TimerSnapshot { Type = TimerType.Infinite, IsPaused = false }, SnapshotTimestampMs = T0 };
        var v = TimerCountdown.Compute(d, T0 + 5 * Min);
        Assert.True(v.IsActive);
        Assert.Null(v.Remaining);
        Assert.Equal(TimerPhase.Work, v.Phase);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(1, "0:01")]
    [InlineData(59_001, "1:00")]
    [InlineData(3_600_000, "1:00:00")]
    [InlineData(5_025_000, "1:23:45")]
    public void Remaining_format(long ms, string expected) => Assert.Equal(expected, TimerCountdown.Format(TimeSpan.FromMilliseconds(ms)));
}

public class ClockTests
{
    [Fact]
    public void Offset_sample_uses_midpoint_and_half_second_correction()
    {
        var pcSent = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var pcRecv = pcSent.AddMilliseconds(200);
        var device = new DateTimeOffset(2025, 1, 1, 14, 0, 10, TimeSpan.FromHours(2));
        var s = ClockOffsetSample.FromExchange(device, pcSent, pcRecv);
        Assert.Equal(TimeSpan.FromMilliseconds(10_400), s.Offset);
        Assert.Equal(TimeSpan.FromMilliseconds(200), s.RoundTrip);
        Assert.False(s.IsWithin(ClockSync.DefaultTolerance));
    }

    [Fact]
    public void Device_clock_applies_offset()
    {
        var t = new ManualTime(DateTimeOffset.FromUnixTimeMilliseconds(1_000_000));
        var c = new DeviceClock(t) { Offset = TimeSpan.FromMilliseconds(2500) };
        Assert.Equal(1_002_500, c.NowUnixMs());
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(997_500), c.ToPcTime(1_000_000));
    }

    [Fact]
    public async Task Measure_reads_device_time_and_picks_best_sample()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/time", "{\"timestamp\":\"2025-10-02T14:30:45+04:00\"}");
        var t = new ManualTime(new DateTimeOffset(2025, 10, 2, 10, 30, 40, TimeSpan.Zero));
        var s = await ClockSync.MeasureAsync(client.Time, t, samples: 2);
        Assert.Equal(TimeSpan.FromMilliseconds(5500), s.Offset);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Set_device_time_to_pc_rounds_to_nearest_second()
    {
        var (client, handler) = TestClient.Create();
        var t = new ManualTime(new DateTimeOffset(2025, 10, 2, 10, 30, 40, 700, TimeSpan.Zero));
        await ClockSync.SetDeviceTimeToPcAsync(client.Time, t);
        Assert.Equal("/api/time/timestamp?timestamp=2025-10-02T10%3A30%3A41Z", handler.Last.PathAndQuery);
    }
}

public class TimerValidationTests
{
    [Fact]
    public void Snapshot_validation_catches_limits()
    {
        var doc = new BusySnapshotDocument
        {
            Snapshot = new TimerSnapshot
            {
                Type = TimerType.Interval,
                CardId = "short",
                IsPaused = false,
                CurrentInterval = 70,
                CurrentIntervalTimeTotalMs = 9L * 3_600_000,
                CurrentIntervalTimeLeftMs = 10L * 3_600_000,
                IntervalSettings = TimerSettings.Interval(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), 40, false),
            },
            SnapshotTimestampMs = 2_000_000,
        };
        var e = TimerValidation.ValidateSnapshot(doc, deviceNowMs: 1_000_000);
        Assert.Contains(e, x => x.Contains("60 s"));
        Assert.Contains(e, x => x.Contains("card_id"));
        Assert.Contains(e, x => x.Contains("current_interval must"));
        Assert.Contains(e, x => x.Contains("8 h"));
        Assert.Contains(e, x => x.Contains("interval_work_ms"));
        Assert.Contains(e, x => x.Contains("cycles"));
    }

    [Fact]
    public void Simple_time_left_over_24h_is_invalid()
    {
        var doc = new BusySnapshotDocument
        {
            Snapshot = new TimerSnapshot { Type = TimerType.Simple, CardId = TimerValidation.NewCardId(), IsPaused = true, TimeLeftMs = TimerLimits.MaxSnapshotTimeLeftMs + 1 },
            SnapshotTimestampMs = 1,
        };
        Assert.Contains(TimerValidation.ValidateSnapshot(doc), x => x.Contains("24 h"));
    }

    [Fact]
    public void Profile_validation_accepts_defaults_and_rejects_long_theme()
    {
        var p = new BusyProfile { Id = TimerValidation.NewCardId(), Title = "Ok", TimerSettings = TimerSettings.Interval(TimerLimits.WorkDefault, TimerLimits.RestDefault, TimerLimits.CyclesDefault, false) };
        Assert.Empty(TimerValidation.ValidateProfile(p));
        Assert.NotEmpty(TimerValidation.ValidateProfile(p with { BusyBarSettings = new BusyBarSettings { Theme = new string('t', 65) } }));
        Assert.NotEmpty(TimerValidation.ValidateProfile(p with { TimerSettings = TimerSettings.Simple(TimeSpan.FromHours(25)) }));
    }

    [Fact]
    public void Title_limit_counts_utf8_bytes()
    {
        var p = new BusyProfile { Id = TimerValidation.NewCardId(), Title = new string('é', 65), TimerSettings = TimerSettings.Infinite() };
        Assert.NotEmpty(TimerValidation.ValidateProfile(p));
    }
}

public class TimerServiceTests
{
    private const long T0 = 1_700_000_000_000;

    [Fact]
    public async Task Pause_reads_current_writes_and_confirms()
    {
        var (client, handler) = TestClient.Create();
        var running = $$$"""{"snapshot":{"type":"SIMPLE","card_id":"00000000-0000-4000-8000-0000000000aa","is_paused":false,"time_left_ms":600000},"snapshot_timestamp_ms":{{{T0}}}}""";
        var paused = $$$"""{"snapshot":{"type":"SIMPLE","card_id":"00000000-0000-4000-8000-0000000000aa","is_paused":true,"time_left_ms":540000},"snapshot_timestamp_ms":{{{T0 + 60_000}}}}""";
        handler.Sequence("GET", "/api/busy/snapshot", () => FakeHandler.Response(200, running), () => FakeHandler.Response(200, paused));
        var svc = new TimerService(client, new TimerController(new FixedClock(T0 + 60_000)));
        var r = await svc.PauseAsync();
        Assert.True(r.Confirmed);
        Assert.Equal(540_000, r.Sent.Snapshot.TimeLeftMs);
        Assert.True(r.Sent.Snapshot.IsPaused);
        Assert.Equal(["GET", "PUT", "GET"], handler.Requests.Select(x => x.Method.Method));
    }

    [Fact]
    public async Task Write_ignored_by_device_is_not_confirmed()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/busy/snapshot", $$$"""{"snapshot":{"type":"NOT_STARTED"},"snapshot_timestamp_ms":{{{T0 - 5}}}}""");
        var svc = new TimerService(client, new TimerController(new FixedClock(T0)));
        var r = await svc.StartSimpleAsync(TimeSpan.FromMinutes(25));
        Assert.False(r.Confirmed);
        Assert.Equal(TimerType.NotStarted, r.Current!.Snapshot.Type);
    }

    [Fact]
    public async Task Start_profile_reads_profile_then_writes_snapshot_with_its_id()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/busy/profiles/custom", """{"sort_order":1,"title":"C","id":"00000000-0000-4000-8000-0000000000cc","timer_settings":{"type":"INFINITE"},"busy_bar_settings":{"theme":"keep_out","show_work_phase_only":false,"trigger_smart_home":true},"profile_timestamp_ms":1}""");
        handler.Json("GET", "/api/busy/snapshot", """{"snapshot":{"type":"NOT_STARTED"},"snapshot_timestamp_ms":1}""");
        var svc = new TimerService(client, new TimerController(new FixedClock(T0))) { VerifyByReadBack = false };
        var r = await svc.StartProfileAsync(ProfileSlot.Custom);
        var put = handler.Requests.Single(x => x.Method == HttpMethod.Put);
        Assert.Contains("\"card_id\":\"00000000-0000-4000-8000-0000000000cc\"", put.BodyText);
        Assert.Contains("\"theme\":\"keep_out\"", put.BodyText);
        Assert.Equal(TimerType.Infinite, r.Sent.Snapshot.Type);
    }

    [Fact]
    public async Task Save_profile_stamps_newer_than_existing()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/busy/profiles/busy", $$$"""{"sort_order":0,"title":"B","id":"00000000-0000-4000-8000-0000000000bb","timer_settings":{"type":"INFINITE"},"busy_bar_settings":{"theme":"busy","show_work_phase_only":false,"trigger_smart_home":true},"profile_timestamp_ms":{{{T0 + 10}}}}""");
        var svc = new TimerService(client, new TimerController(new FixedClock(T0)));
        var p = new BusyProfile { Id = "00000000-0000-4000-8000-0000000000bb", Title = "New", TimerSettings = TimerSettings.Simple(TimeSpan.FromMinutes(30)) };
        await svc.SaveProfileAsync(ProfileSlot.Busy, p);
        var put = handler.Requests.Single(x => x.Method == HttpMethod.Put);
        Assert.Contains($"\"profile_timestamp_ms\":{T0 + 11}", put.BodyText);
    }
}
