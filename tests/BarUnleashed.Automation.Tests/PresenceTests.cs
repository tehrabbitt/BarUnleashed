// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Automation.TimerControl;

namespace BarUnleashed.Automation.Tests;

public class PresenceSourceTests
{
    private const string TeamsLogs = "/fake/Teams/Logs";

    [Fact]
    public void Microphone_reports_holders_and_ignores_stopped_or_ignored_apps()
    {
        var (env, reg, procs, _, _, _) = Env.Create();
        procs.Add("Zoom").Add("obs64");
        reg.SetMic("C:#Users#demo#AppData#Roaming#Zoom#bin#Zoom.exe", 133_000_000_000_000_000, 0, packaged: false);
        reg.SetMic("C:#Program Files#obs-studio#bin#64bit#obs64.exe", 133_000_000_000_000_000, 0, packaged: false);
        reg.SetMic("C:#Old#Tool.exe", 133_000_000_000_000_000, 133_000_000_000_100_000, packaged: false);
        reg.SetMic("C:#Crashed#Ghost.exe", 133_000_000_000_000_000, 0, packaged: false);
        reg.SetMic("Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe", 133_000_000_000_000_000, 0, packaged: true);

        var users = MicrophoneConsentStore.ReadActiveUsers(reg, procs);
        Assert.Contains(users, u => u.ExecutableName == "Zoom" && u.ExecutablePath == @"C:\Users\demo\AppData\Roaming\Zoom\bin\Zoom.exe");
        Assert.Contains(users, u => u.Packaged && u.DisplayName == "Microsoft.WindowsSoundRecorder");
        Assert.DoesNotContain(users, u => u.ExecutableName == "Tool");
        Assert.DoesNotContain(users, u => u.ExecutableName == "Ghost");

        var src = new MicrophoneInUseSource(env, ignoredApps: ["obs64", "SoundRecorder"]);
        var r = src.PollNow();
        Assert.Equal(PresenceState.InCall, r.State);
        Assert.Equal("Zoom", r.Application);
        Assert.Contains("Zoom.exe", r.Detail);
        Assert.Single(src.Users);

        reg.Clear();
        Assert.Equal(PresenceState.Idle, src.PollNow().State);
    }

    [Fact]
    public void Unsupported_platform_reports_unknown()
    {
        var (env, _, _, _, _, _) = Env.Create();
        var off = env with { Supported = false };
        foreach (var s in new IPresenceSource[] { new MicrophoneInUseSource(off), new TeamsPresenceSource(off, logFolder: TeamsLogs), new ZoomPresenceSource(off), new WebexPresenceSource(off) })
        {
            var r = ((PollingPresenceSource)s).PollNow();
            Assert.Equal(PresenceState.Unknown, r.State);
            Assert.NotNull(s.LastError);
        }
    }

    [Fact]
    public void Teams_availability_from_logs()
    {
        var (env, _, procs, _, logs, clock) = Env.Create();
        var teams = new TeamsPresenceSource(env, logFolder: TeamsLogs);
        Assert.Equal("Teams is not running", teams.PollNow().Detail);

        procs.Add("ms-teams");
        var main = TeamsLogs + "/MSTeams_2026-12-01_09-00-00.00.log";
        logs.Append(main, "2026-12-01T09:00:01 Info TaskbarBadgeServiceLegacy: SetTaskbarIconOverlay overlay description:No items, status Available\n", clock.UtcNow);
        var r = teams.PollNow();
        Assert.Equal(PresenceState.Idle, r.State);
        Assert.Equal("Available", teams.Availability);

        logs.Append(main, "2026-12-01T09:05:00 Info UserDataCrossCloudModule: BroadcastGlobalState: { availability: InAMeeting, unread notification count: 0 }\n", clock.UtcNow);
        Assert.Equal(PresenceState.InMeeting, teams.PollNow().State);

        logs.Append(main, "2026-12-01T09:06:00 Info overlay: 2 items, status Presenting\n", clock.UtcNow);
        Assert.Equal(PresenceState.Presenting, teams.PollNow().State);

        logs.Append(main, "2026-12-01T09:07:00 Info overlay description:No items, status Do not disturb\n", clock.UtcNow);
        var dnd = teams.PollNow();
        Assert.Equal(PresenceState.Idle, dnd.State);
        Assert.Contains("Do not disturb", dnd.Detail);
    }

    [Fact]
    public void Teams_call_markers_partial_lines_and_mic()
    {
        var (env, reg, procs, _, logs, clock) = Env.Create();
        procs.Add("ms-teams");
        var teams = new TeamsPresenceSource(env, logFolder: TeamsLogs);
        var media = TeamsLogs + "/MSTeamsNM_SlimCore_2026-12-01_09-00-00.00.log";
        logs.Append(media, "x SlimCoreModule::WindowContentProtectionProvider: SetWindowContentProtection hwnd=1\n", clock.UtcNow);
        Assert.Equal(PresenceState.InCall, teams.PollNow().State);

        logs.Append(media, "x SlimCoreModule::WindowContentProtectionProvider: Unregister", clock.UtcNow);
        Assert.Equal(PresenceState.InCall, teams.PollNow().State);
        logs.Append(media, "Call id=1\n", clock.UtcNow);
        Assert.Equal(PresenceState.Idle, teams.PollNow().State);

        reg.SetMic("MSTeams_8wekyb3d8bbwe", 133_000_000_000_000_000, 0, packaged: true);
        var r = teams.PollNow();
        Assert.Equal(PresenceState.InCall, r.State);
        Assert.Contains("microphone", r.Detail);
    }

    [Fact]
    public void Teams_without_log_folder_still_uses_microphone()
    {
        var (env, reg, procs, _, _, _) = Env.Create();
        procs.Add("ms-teams");
        var teams = new TeamsPresenceSource(env, logFolder: "/missing");
        Assert.Contains("log folder not found", teams.PollNow().Detail);
        reg.SetMic("MSTeams_8wekyb3d8bbwe", 1, 0, packaged: true);
        Assert.Equal(PresenceState.InCall, teams.PollNow().State);
    }

    [Theory]
    [InlineData("InACall", PresenceState.InCall)]
    [InlineData("In a call", PresenceState.InCall)]
    [InlineData("InAConferenceCall", PresenceState.InCall)]
    [InlineData("InAMeeting", PresenceState.InMeeting)]
    [InlineData("Presenting", PresenceState.Presenting)]
    [InlineData("Busy", PresenceState.Idle)]
    [InlineData("PresenceUnknown", PresenceState.Unknown)]
    public void Teams_availability_mapping(string raw, PresenceState expected) =>
        Assert.Equal(expected, TeamsPresenceSource.MapAvailability(raw));

    [Fact]
    public void Log_tailer_follows_rotation()
    {
        var (_, _, _, _, logs, clock) = Env.Create();
        var t = new LogTailer(logs, "/l", "a_*.log", initialScanBytes: 10);
        logs.Append("/l/a_1.log", "old line that is long\nrecent\n", clock.UtcNow);
        var first = t.ReadNewLines(out var switched);
        Assert.True(switched);
        Assert.Contains("recent", first);
        logs.Append("/l/a_1.log", "next\n", clock.UtcNow);
        Assert.Equal(["next"], t.ReadNewLines(out _));
        clock.Advance(TimeSpan.FromSeconds(1));
        logs.Append("/l/a_2.log", "fresh\n", clock.UtcNow);
        Assert.Equal(["fresh"], t.ReadNewLines(out switched));
        Assert.True(switched);
        Assert.Empty(t.ReadNewLines(out _));
    }

    [Fact]
    public void Zoom_signals()
    {
        var (env, reg, procs, wins, _, _) = Env.Create();
        var zoom = new ZoomPresenceSource(env);
        Assert.Equal(PresenceState.Idle, zoom.PollNow().State);

        procs.Add("Zoom", 42);
        wins.Items.Add(new WindowInfo(42, "ZPPTMainFrmWndClassEx", "Zoom Workplace"));
        Assert.Equal(PresenceState.Idle, zoom.PollNow().State);

        wins.Items.Add(new WindowInfo(42, "ConfMultiTabContentWndClass", "Zoom Meeting"));
        Assert.Equal(PresenceState.InMeeting, zoom.PollNow().State);

        wins.Items.Add(new WindowInfo(7, "ZPContentViewWndClass", "Zoom Meeting"));
        reg.SetMic("C:#Users#demo#AppData#Roaming#Zoom#bin#Zoom.exe", 5, 0, packaged: false);
        Assert.Equal(PresenceState.InCall, zoom.PollNow().State);

        procs.Add("CptHost");
        var r = zoom.PollNow();
        Assert.Equal(PresenceState.Presenting, r.State);
        Assert.Contains("screen share", r.Detail);
    }

    [Fact]
    public void Zoom_ignores_meeting_windows_of_other_processes()
    {
        var (env, _, procs, wins, _, _) = Env.Create();
        procs.Add("Zoom", 42);
        wins.Items.Add(new WindowInfo(99, "ZPContentViewWndClass", "Zoom Meeting"));
        Assert.Equal(PresenceState.Idle, new ZoomPresenceSource(env).PollNow().State);
    }

    [Fact]
    public void Webex_signals()
    {
        var (env, reg, procs, _, _, _) = Env.Create();
        var webex = new WebexPresenceSource(env);
        Assert.Equal("Webex is not running", webex.PollNow().Detail);
        procs.Add("CiscoCollabHost");
        Assert.Equal(PresenceState.Idle, webex.PollNow().State);
        procs.Add("webexhost");
        Assert.Equal(PresenceState.InMeeting, webex.PollNow().State);
        reg.SetMic("C:#Program Files#Cisco Spark#CiscoCollabHost.exe", 5, 0, packaged: false);
        Assert.Equal(PresenceState.InCall, webex.PollNow().State);
        procs.Add("washost");
        Assert.Equal(PresenceState.Presenting, webex.PollNow().State);
    }

    [Fact]
    public void Changed_event_fires_only_on_change()
    {
        var (env, reg, procs, _, _, _) = Env.Create();
        procs.Add("Zoom");
        var src = new MicrophoneInUseSource(env);
        var events = 0;
        src.Changed += (_, _) => events++;
        src.PollNow();
        src.PollNow();
        reg.SetMic("C:#Zoom.exe", 5, 0, packaged: false);
        src.PollNow();
        src.PollNow();
        Assert.Equal(2, events);
    }
}

public class PresenceCoordinatorTests
{
    private sealed class FakeTimer : IAutomationTimer
    {
        public bool Active { get; set; }
        public bool Paused { get; set; }
        public List<TimerAction> Actions { get; } = [];
        public Task<TimerState?> GetStateAsync(CancellationToken ct) => Task.FromResult<TimerState?>(new TimerState(Active, Paused, "Simple", null, "Work"));
        public Task<bool> RunAsync(TimerAction action, TimerStartOptions? start, CancellationToken ct)
        {
            Actions.Add(action);
            switch (action)
            {
                case TimerAction.Start: Active = true; Paused = false; break;
                case TimerAction.Pause: Paused = true; break;
                case TimerAction.Resume: Paused = false; break;
                case TimerAction.Stop: Active = false; break;
            }
            return Task.FromResult(true);
        }
    }

    private static (PresenceCoordinator C, FakeSource Mic, FakeSource Teams, NotificationPresenter P, ManualClock Clock, FakeTimer T) Create(
        IReadOnlyList<PresenceRule>? rules = null)
    {
        var clock = new ManualClock();
        var bar = new FakeBar();
        var p = new NotificationPresenter(() => bar, new PresenterOptions(), clock);
        var mic = new FakeSource("microphone");
        var teams = new FakeSource("teams");
        var t = new FakeTimer();
        var c = new PresenceCoordinator([mic, teams], p, t, new PresenceCoordinatorOptions
        {
            OnDelay = TimeSpan.FromSeconds(3),
            OffDelay = TimeSpan.FromSeconds(8),
            Rules = rules ?? PresenceRule.Defaults(),
        }, clock);
        return (c, mic, teams, p, clock, t);
    }

    [Fact]
    public void Merge_prefers_specific_states_and_app_sources()
    {
        var merged = PresenceCoordinator.Merge([
            new PresenceReading(PresenceState.InCall, "microphone"),
            new PresenceReading(PresenceState.InCall, "zoom"),
            new PresenceReading(PresenceState.Idle, "teams"),
        ]);
        Assert.Equal("zoom", merged.Source);
        Assert.Equal(PresenceState.Presenting, PresenceCoordinator.Merge([
            new PresenceReading(PresenceState.InCall, "microphone"), new PresenceReading(PresenceState.Presenting, "teams")]).State);
        Assert.Equal(PresenceState.Idle, PresenceCoordinator.Merge([new PresenceReading(PresenceState.Idle, "x"), PresenceReading.Unknown("y")]).State);
        Assert.Equal(PresenceState.Unknown, PresenceCoordinator.Merge([PresenceReading.Unknown("y")]).State);
    }

    [Fact]
    public void Debounce_on_and_hysteresis_off()
    {
        var (c, mic, _, p, clock, _) = Create();
        mic.Set(PresenceState.Idle);
        c.Evaluate();
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(1));
        c.Evaluate();
        Assert.False(p.Contains("presence"));

        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        Assert.True(p.Contains("presence"));
        Assert.Equal("ON CALL", p.GetQueue().Single().Text);
        Assert.True(p.GetQueue().Single().Sticky);

        mic.Set(PresenceState.Idle);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(5));
        c.Evaluate();
        mic.Set(PresenceState.InCall);
        c.Evaluate();
        Assert.True(p.Contains("presence"));

        mic.Set(PresenceState.Idle);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(9));
        c.Evaluate();
        Assert.False(p.Contains("presence"));
        Assert.Equal(PresenceState.Idle, c.GetSnapshot().Effective.State);
    }

    [Fact]
    public void Short_blip_never_reaches_the_bar()
    {
        var (c, mic, _, p, clock, _) = Create();
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(2));
        c.Evaluate();
        mic.Set(PresenceState.Idle);
        clock.Advance(TimeSpan.FromSeconds(10));
        c.Evaluate();
        Assert.False(p.Contains("presence"));
    }

    [Fact]
    public void Most_specific_rule_wins()
    {
        var rules = new List<PresenceRule>
        {
            new() { Match = PresenceMatch.Any, Text = "BUSY" },
            new() { Match = PresenceMatch.InMeeting, Text = "MEETING", Animation = "meeting", Icon = null },
            new() { Match = PresenceMatch.InCall, Source = "teams", Text = "TEAMS CALL" },
        };
        var (c, mic, teams, p, clock, _) = Create(rules);
        teams.Set(PresenceState.InMeeting);
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        var q = p.GetQueue().Single();
        Assert.Equal("MEETING", q.Text);

        teams.Set(PresenceState.InCall);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        Assert.Equal("TEAMS CALL", p.GetQueue().Single().Text);
        Assert.Equal("TEAMS CALL", c.GetSnapshot().ActiveRule!.Text);

        teams.Set(PresenceState.Idle);
        mic.Set(PresenceState.InCall);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        Assert.Equal("BUSY", p.GetQueue().Single().Text);
    }

    [Fact]
    public void Disabled_rules_show_nothing()
    {
        var (c, mic, _, p, clock, _) = Create([new PresenceRule { Enabled = false }]);
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        Assert.Empty(p.GetQueue());
    }

    [Fact]
    public async Task Pause_on_call_resumes_only_what_it_paused()
    {
        var (c, mic, _, _, clock, t) = Create([new PresenceRule { OnStart = PresenceTimerAction.Pause, OnEnd = PresenceTimerAction.Resume }]);
        t.Active = true;
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        await c.LastTimerAction;
        Assert.Equal([TimerAction.Pause], t.Actions);

        mic.Set(PresenceState.Idle);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(9));
        c.Evaluate();
        await c.LastTimerAction;
        Assert.Equal([TimerAction.Pause, TimerAction.Resume], t.Actions);
    }

    [Fact]
    public async Task Never_touches_a_session_the_user_controls()
    {
        var (c, mic, _, _, clock, t) = Create([new PresenceRule { OnStart = PresenceTimerAction.Start, OnEnd = PresenceTimerAction.Stop }]);
        t.Active = true;
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        await c.LastTimerAction;
        mic.Set(PresenceState.Idle);
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(9));
        c.Evaluate();
        await c.LastTimerAction;
        Assert.Empty(t.Actions);

        var (c2, mic2, _, _, clock2, t2) = Create([new PresenceRule { OnStart = PresenceTimerAction.Start, OnEnd = PresenceTimerAction.Stop, TimerMinutes = 30 }]);
        mic2.Set(PresenceState.InCall);
        clock2.Advance(TimeSpan.FromSeconds(3));
        c2.Evaluate();
        clock2.Advance(TimeSpan.FromSeconds(3));
        c2.Evaluate();
        await c2.LastTimerAction;
        mic2.Set(PresenceState.Idle);
        c2.Evaluate();
        clock2.Advance(TimeSpan.FromSeconds(9));
        c2.Evaluate();
        await c2.LastTimerAction;
        Assert.Equal([TimerAction.Start, TimerAction.Stop], t2.Actions);
    }

    [Fact]
    public void Stop_dismisses_the_status()
    {
        var (c, mic, _, p, clock, _) = Create();
        mic.Set(PresenceState.InCall);
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        clock.Advance(TimeSpan.FromSeconds(3));
        c.Evaluate();
        Assert.True(p.Contains("presence"));
        c.Stop();
        Assert.False(p.Contains("presence"));
    }
}
