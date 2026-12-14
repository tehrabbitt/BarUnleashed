// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Capabilities;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Simulator;

namespace BarUnleashed.Integration.Tests;

public class ClientAgainstSimulatorTests
{
    static Task<SimulatorHost> StartAsync(string scenario = "default", string transport = "usb") =>
        SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0", Scenario = scenario, Transport = transport });

    static BusyBarClient Client(SimulatorHost sim, string? token = null) =>
        new(new HttpClient(), new Uri(sim.Url.TrimEnd('/') + "/"), token);

    [Fact]
    public async Task Identity_and_capabilities()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        var caps = await CapabilityProbe.DetectAsync(bar);
        var status = await bar.System.GetStatusAsync();
        Assert.False(string.IsNullOrEmpty(status.Device?.SerialNumber));
        Assert.True(caps.TimerSnapshot);
    }

    [Fact]
    public async Task Name_and_brightness_round_trip()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        await bar.Name.SetAsync("Desk Bar");
        Assert.Contains("Desk Bar", (await bar.Name.GetAsync()).ToString());
        await bar.Display.SetBrightnessAsync(Brightness.Fixed(42));
        Assert.Contains("42", (await bar.Display.GetBrightnessAsync()).ToString());
    }

    [Fact]
    public async Task Timer_start_pause_stop_is_adopted_by_device()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim);
        var clock = new DeviceClock();
        clock.Apply(await ClockSync.MeasureAsync(bar.Time));
        var timer = new TimerService(bar, new TimerController(clock));

        var started = await timer.StartSimpleAsync(TimeSpan.FromMinutes(25));
        Assert.True(started.Confirmed);
        var view = TimerCountdown.Compute(await bar.Timer.GetSnapshotAsync(), clock);
        Assert.True(view.IsActive);
        Assert.Equal(TimerPhase.Work, view.Phase);

        Assert.True((await timer.PauseAsync()).Confirmed);
        Assert.True(TimerCountdown.Compute(await bar.Timer.GetSnapshotAsync(), clock).IsPaused);
        Assert.True((await timer.StopAsync()).Confirmed);
        Assert.False(TimerCountdown.Compute(await bar.Timer.GetSnapshotAsync(), clock).IsActive);
    }

    [Fact]
    public async Task Wrong_token_on_usb_is_forbidden()
    {
        await using var sim = await StartAsync();
        var bar = Client(sim, "wrongtoken123");
        await Assert.ThrowsAsync<BusyBarForbiddenException>(() => bar.System.GetStatusAsync());
    }

    [Fact]
    public async Task Locked_wifi_is_forbidden_but_access_is_readable()
    {
        await using var sim = await StartAsync("locked-wifi", "wifi");
        var bar = Client(sim);
        await bar.Access.GetAsync();
        await Assert.ThrowsAsync<BusyBarForbiddenException>(() => bar.System.GetStatusAsync());
    }

    [Fact]
    public async Task Screen_snapshot_and_lists_decode()
    {
        await using var sim = await StartAsync("timer-running");
        var bar = Client(sim);
        var frame = await bar.Screen.GetFrameAsync(DisplayId.Front);
        Assert.Equal(72 * 16 * 4, frame.ToRgba().Length);
        Assert.NotEmpty(await bar.Apps.ListAsync());
        Assert.NotEmpty(await bar.Time.GetTimezoneListAsync());
        await bar.Wifi.GetStatusAsync();
        await bar.Ble.GetStatusAsync();
        await bar.Update.GetStatusAsync();
        await bar.Storage.GetStatusAsync();
        await bar.Account.GetStatusAsync();
        await bar.SmartHome.GetPairingAsync();
    }

    [Fact]
    public async Task Live_stream_delivers_state_and_frames()
    {
        await using var sim = await StartAsync("timer-running");
        var transport = new NetworkDeviceTransport(new DeviceEndpoint(new Uri(sim.Url.TrimEnd('/') + "/"), TransportKind.Usb));
        await using var stream = transport.CreateStateStreamClient();
        var gotState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stream.StateUpdated += (_, s) => { if (s.TimerJson is not null) gotState.TrySetResult(); };
        stream.FrameReceived += (_, f) => { if (f.Image.Width == 72 && f.Image.Height == 16) gotFrame.TrySetResult(); };
        stream.Start();
        await Task.WhenAll(gotState.Task, gotFrame.Task).WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Usb_probe_finds_simulator()
    {
        await using var sim = await StartAsync();
        var uri = new Uri(sim.Url);
        await using var probe = new UsbProbe(new UsbProbeOptions { DeviceAddress = System.Net.IPAddress.Loopback, Port = uri.Port, RequireAdapter = false });
        var state = await probe.ProbeOnceAsync();
        Assert.Equal(UsbProbeStatus.Connected, state.Status);
        Assert.False(string.IsNullOrEmpty(state.Device?.SerialNumber));
    }
}
