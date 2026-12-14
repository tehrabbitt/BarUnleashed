// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Text;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Core.Api;
using Sim = BarUnleashed.Simulator;

namespace BarUnleashed.Automation.Tests;

public class SimulatorIntegrationTests
{
    private static Task<Sim.SimulatorHost> StartAsync(string scenario = "default") =>
        Sim.SimulatorHost.StartAsync(new Sim.SimulatorOptions { Urls = "http://127.0.0.1:0", Scenario = scenario });

    private static BusyBarClient Client(Sim.SimulatorHost sim) => new(new HttpClient(), new Uri(sim.Url.TrimEnd('/') + "/"));

    [Fact]
    public async Task Presenter_draws_and_clears_on_the_simulated_bar()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MinDrawInterval = TimeSpan.Zero });
        p.Enqueue(new BarNotification { Id = "sim", Title = "CI", Text = "All green", Icon = "check", BackText = "owner", Duration = 0, Sound = "volume_change" });
        await p.TickAsync();
        Assert.Null(p.GetStatus().LastError);
        lock (sim.State.Sync)
        {
            Assert.Equal("barunleashed", sim.State.Draw.AppName);
            Assert.Contains(NotificationRenderer.TextId, sim.State.Draw.Elements.Keys);
            Assert.Contains(NotificationRenderer.IconId, sim.State.Draw.Elements.Keys);
            Assert.Equal("back", sim.State.Draw.Elements[NotificationRenderer.BackId].Display);
        }

        p.Enqueue(new BarNotification { Id = "sim", Text = "Replaced", Duration = 0 });
        await p.TickAsync();
        lock (sim.State.Sync)
        {
            Assert.DoesNotContain(NotificationRenderer.IconId, sim.State.Draw.Elements.Keys);
            Assert.DoesNotContain(NotificationRenderer.TitleId, sim.State.Draw.Elements.Keys);
        }

        p.Dismiss("sim");
        await p.TickAsync();
        lock (sim.State.Sync) Assert.False(sim.State.Draw.Active);
    }

    [Fact]
    public async Task Custom_image_is_uploaded_to_the_simulated_bar()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MinDrawInterval = TimeSpan.Zero });
        var img = new Core.Draw.PixelBuffer(20, 20);
        img.Clear(0, 255, 0, 255);
        p.Enqueue(new BarNotification { Text = "pic", Image = Convert.ToBase64String(Core.Draw.PngEncoder.Encode(img)) });
        await p.TickAsync();
        Assert.Null(p.GetStatus().LastError);
        var listing = await bar.Storage.ListAsync("/ext/user_assets/barunleashed");
        Assert.Contains(listing, e => e.Name.StartsWith("icon_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Running_timer_session_holds_notifications()
    {
        await using var sim = await StartAsync("timer-running");
        var bar = Client(sim);
        var clock = new ManualClock();
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MinDrawInterval = TimeSpan.Zero }, clock,
            new SnapshotTimerSessionProbe(clock, TimeSpan.Zero));
        p.Enqueue(new BarNotification { Text = "wait" });
        await p.TickAsync();
        Assert.True(p.GetStatus().HeldByTimer);
        lock (sim.State.Sync) Assert.False(sim.State.Draw.Active);

        await bar.Timer.SetSnapshotAsync(new Core.Models.BusySnapshotDocument
        {
            Snapshot = Core.Models.TimerSnapshot.NotStarted,
            SnapshotTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000,
        });
        clock.Advance(TimeSpan.FromSeconds(6));
        await p.TickAsync();
        Assert.False(p.GetStatus().HeldByTimer);
        lock (sim.State.Sync) Assert.True(sim.State.Draw.Active);
    }

    [Fact]
    public async Task Draw_refused_by_the_simulator_during_session_is_held_not_dropped()
    {
        await using var sim = await StartAsync("timer-running");
        var bar = Client(sim);
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MinDrawInterval = TimeSpan.Zero }, new ManualClock(),
            new AlwaysIdleProbe());
        p.Enqueue(new BarNotification { Text = "x" });
        await p.TickAsync();
        Assert.Single(p.GetQueue());
    }

    private sealed class AlwaysIdleProbe : ITimerSessionProbe
    {
        public Task<bool> IsSessionActiveAsync(IBusyBarClient client, CancellationToken ct) => Task.FromResult(false);
    }

    [Fact]
    public async Task Timer_control_against_simulator()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        var t = new TimerControl.BarTimerControl(() => bar);
        Assert.True(await t.RunAsync(TimerControl.TimerAction.Start, new TimerControl.TimerStartOptions { Duration = TimeSpan.FromMinutes(25) }, default));
        var s = await t.GetStateAsync(default);
        Assert.True(s!.Active);
        Assert.True(await t.RunAsync(TimerControl.TimerAction.Pause, null, default));
        Assert.True((await t.GetStateAsync(default))!.Paused);
        Assert.True(await t.RunAsync(TimerControl.TimerAction.Stop, null, default));
        Assert.False((await t.GetStateAsync(default))!.Active);
    }
}

public class HostTests
{
    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task Host_starts_server_presenter_and_presence_from_settings()
    {
        await using var sim = await Sim.SimulatorHost.StartAsync(new Sim.SimulatorOptions { Urls = "http://127.0.0.1:0" });
        var bar = new BusyBarClient(new HttpClient(), new Uri(sim.Url.TrimEnd('/') + "/"));
        var (env, reg, procs, _, _, _) = Env.Create();
        var token = "host-test-token";
        await using var host = new AutomationHost(() => bar, () => token, new AutomationHostOptions { Environment = env, AppVersion = "1.2.3" });

        var settings = new AutomationSettings();
        settings.Server.Enabled = true;
        settings.Server.Port = FreePort();
        settings.Server.RequireTokenOnLoopback = true;
        settings.Presence.Enabled = true;
        settings.Presence.OnDelaySeconds = 0;
        settings.Presence.PollSeconds = 1;
        await host.StartAsync(settings);

        var health = host.GetHealth();
        Assert.True(health.ServerRunning);
        Assert.Equal(settings.Server.Port, health.ServerPort);
        Assert.NotNull(host.Presence);
        Assert.Equal(4, host.Presence!.Sources.Count);

        using var http = new HttpClient { BaseAddress = new Uri(health.ServerUrl!) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("v1/status")).StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var status = await http.GetStringAsync("v1/status");
        Assert.Contains("\"connected\":true", status);
        Assert.Contains("\"version\":\"1.2.3\"", status);

        var post = await http.PostAsync("v1/notify", new StringContent("""{"text":"from host","duration":0}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, post.StatusCode);
        for (var i = 0; i < 100; i++)
        {
            lock (sim.State.Sync) if (sim.State.Draw.Active) break;
            await Task.Delay(20);
        }
        lock (sim.State.Sync) Assert.True(sim.State.Draw.Active);

        procs.Add("Zoom");
        reg.SetMic("C:#Zoom#Zoom.exe", 5, 0, packaged: false);
        for (var i = 0; i < 150 && !host.Presenter.Contains("presence"); i++) await Task.Delay(20);
        Assert.True(host.Presenter.Contains("presence"));
        Assert.Equal(PresenceState.InCall, host.GetHealth().Presence!.Effective.State);

        settings.Server.Enabled = false;
        await host.ApplySettingsAsync(settings);
        Assert.False(host.GetHealth().ServerRunning);
        Assert.NotNull(host.Presence);

        await host.StopAsync();
        Assert.False(host.IsRunning);
        Assert.Null(host.Presence);
    }

    [Fact]
    public async Task Port_in_use_is_reported_not_thrown()
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        try
        {
            var port = ((IPEndPoint)blocker.LocalEndpoint).Port;
            await using var host = new AutomationHost(() => null, () => null);
            var s = new AutomationSettings();
            s.Server.Enabled = true;
            s.Server.Port = port;
            await host.StartAsync(s);
            var h = host.GetHealth();
            Assert.False(h.ServerRunning);
            Assert.Contains(h.RecentErrors, e => e.Component == "server");
        }
        finally { blocker.Stop(); }
    }
}
