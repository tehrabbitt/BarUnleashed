// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Ble.Testing;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link.Stream;
using BarUnleashed.Simulator;

namespace BarUnleashed.Ble.Tests;

public class EndToEndTests
{
    private static Task<SimulatorHost> StartSimAsync(string scenario = "default") =>
        SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0", Scenario = scenario, Transport = "usb" });

    private static async Task<(FakeGattLink link, BleConnection conn, BleDeviceTransport transport)> ConnectAsync(SimulatorHost sim, int mtu = 240)
    {
        var link = new FakeGattLink(new FakeGattLinkOptions { HttpTarget = new Uri(sim.Url), MaxPduSize = mtu });
        var conn = new BleConnection(link, new BleConnectionOptions
        {
            ReconnectDelays = [TimeSpan.FromMilliseconds(100)],
            Tunnel = new() { ResetSettleDelay = TimeSpan.FromMilliseconds(50), ResetPollInterval = TimeSpan.FromMilliseconds(20) },
        });
        await conn.ConnectAsync();
        return (link, conn, new BleDeviceTransport(conn));
    }

    [Fact]
    public async Task Status_brightness_timer_stream_and_frame_through_ble()
    {
        await using var sim = await StartSimAsync();
        var (link, conn, transport) = await ConnectAsync(sim);
        await using var _ = link;
        await using var __ = conn;

        Assert.Equal(BleConnectionState.Connected, conn.State);
        Assert.Equal("SIM0000000000001", conn.Device!.SerialNumber);
        Assert.False(string.IsNullOrEmpty(conn.Device.ApiVersion));
        Assert.Equal(BleDeviceTransport.TransportKindBle, transport.Endpoint.Transport);
        Assert.Equal("SIM0000000000001", transport.Endpoint.SerialNumber);

        var diagnostics = new List<string>();
        conn.Tunnel.Diagnostic += (_, d) => { lock (diagnostics) diagnostics.Add(d); };
        using var http = transport.CreateHttpClient();
        var bar = new BusyBarClient(http, transport.BaseAddress);
        var status = await bar.System.GetStatusAsync();
        Assert.Equal("SIM0000000000001", status.Device?.SerialNumber);

        await using var stream = transport.CreateStateStreamClient();
        var gotFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotBrightness42 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotTimer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stream.FrameReceived += (_, f) => { if (f.Image.Width == 72 && f.Image.Height == 16) gotFrame.TrySetResult(); };
        stream.StateUpdated += (_, s) =>
        {
            if (s.Brightness?.ManualLevel == 42) gotBrightness42.TrySetResult();
            if (s.TimerJson?.Contains("SIMPLE") == true) gotTimer.TrySetResult();
        };
        stream.Start();

        await bar.Display.SetBrightnessAsync(Brightness.Fixed(42));
        Assert.Contains("42", (await bar.Display.GetBrightnessAsync()).ToString());

        var clock = new DeviceClock();
        clock.Apply(await ClockSync.MeasureAsync(bar.Time));
        var timer = new TimerService(bar, new TimerController(clock));
        Assert.True((await timer.StartSimpleAsync(TimeSpan.FromMinutes(25))).Confirmed);
        Assert.True(TimerCountdown.Compute(await bar.Timer.GetSnapshotAsync(), clock).IsActive);

        await Task.WhenAll(gotFrame.Task, gotBrightness42.Task, gotTimer.Task).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(StreamConnectionState.Connected, stream.ConnectionState);
        Assert.NotNull(stream.Current.Name);
        Assert.NotNull(stream.Current.Power);
        Assert.True((await timer.StopAsync()).Confirmed);
        lock (diagnostics) Assert.DoesNotContain(diagnostics, d => d.Contains("No response") || d.Contains("stalled"));
        Assert.Equal(0, conn.Tunnel.ResetCount);
    }

    [Theory]
    [InlineData(23)]
    [InlineData(100)]
    [InlineData(185)]
    public async Task Small_mtu_http_works(int mtu)
    {
        await using var sim = await StartSimAsync();
        var (link, conn, transport) = await ConnectAsync(sim, mtu);
        await using var _ = link;
        await using var __ = conn;
        Assert.True(conn.Device!.StateStreamMayBeTruncated);
        using var http = transport.CreateHttpClient();
        var bar = new BusyBarClient(http, transport.BaseAddress);
        await bar.Name.SetAsync("Desk Bar");
        Assert.Contains("Desk Bar", (await bar.Name.GetAsync()).ToString());
        Assert.All(link.WriteSizes, s => Assert.True(s <= mtu - 3));
    }

    [Fact]
    public async Task Screen_snapshot_over_ble()
    {
        await using var sim = await StartSimAsync("timer-running");
        var (link, conn, transport) = await ConnectAsync(sim);
        await using var _ = link;
        await using var __ = conn;
        using var http = transport.CreateHttpClient();
        var bar = new BusyBarClient(http, transport.BaseAddress);
        var frame = await bar.Screen.GetFrameAsync(DisplayId.Front);
        Assert.Equal(72 * 16 * 4, frame.ToRgba().Length);
    }

    [Fact]
    public async Task Reconnects_after_link_loss_and_resets_session()
    {
        await using var sim = await StartSimAsync();
        var (link, conn, transport) = await ConnectAsync(sim);
        await using var _ = link;
        await using var __ = conn;
        using var http = transport.CreateHttpClient();
        await http.GetStringAsync("/api/version");
        var counterBefore = link.SessionCounter;
        Assert.True(counterBefore > 0);

        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sawReconnecting = false;
        conn.StateChanged += (_, e) =>
        {
            if (e.Current == BleConnectionState.Reconnecting) sawReconnecting = true;
            if (e.Current == BleConnectionState.Connected && sawReconnecting) reconnected.TrySetResult();
        };
        link.SimulateLinkLoss();
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("api_semver", await http.GetStringAsync("/api/version"));
        Assert.True(link.ClientResets >= 1);
    }

    [Fact]
    public async Task Foreign_session_activity_is_recovered()
    {
        await using var sim = await StartSimAsync();
        var (link, conn, transport) = await ConnectAsync(sim);
        await using var _ = link;
        await using var __ = conn;
        using var http = transport.CreateHttpClient();
        link.SetSessionCounter(500);
        var resets = conn.Tunnel.ResetCount;
        Assert.Contains("api_semver", await http.GetStringAsync("/api/version"));
        Assert.Equal(resets + 1, conn.Tunnel.ResetCount);
    }

    [Fact]
    public async Task Missing_tunnel_service_fails_with_service_missing()
    {
        await using var link = new FakeGattLink(new FakeGattLinkOptions { IncludeTunnelService = false, ForwardStateStream = false });
        await using var conn = new BleConnection(link);
        var ex = await Assert.ThrowsAsync<BleTransportException>(() => conn.ConnectAsync());
        Assert.Equal(BleErrorKind.ServiceMissing, ex.Kind);
        Assert.Equal(BleConnectionState.Failed, conn.State);
    }

    [Fact]
    public async Task Connect_failure_is_reported()
    {
        await using var link = new FakeGattLink(new FakeGattLinkOptions
        {
            ForwardStateStream = false,
            ConnectFailure = () => new BleTransportException(BleErrorKind.BondedToAnotherHost),
        });
        await using var conn = new BleConnection(link);
        var ex = await Assert.ThrowsAsync<BleTransportException>(() => conn.ConnectAsync());
        Assert.Equal(BleErrorKind.BondedToAnotherHost, ex.Kind);
        Assert.Contains("another", ex.FriendlyMessage);
    }

    [Fact]
    public async Task Scanner_and_tracker_find_the_simulated_bar()
    {
        await using var scanner = FakeBleScanner.ForSimulator(interval: TimeSpan.FromMilliseconds(20));
        var tracker = new BleDeviceTracker();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await tracker.RunAsync(scanner, cts.Token);
        var bar = Assert.Single(tracker.Bars);
        Assert.Equal("BUSY Bar SIM", bar.Name);
        Assert.True(bar.IsPairingMode);
        Assert.Equal("02:00:00:00:00:03", bar.AddressText);
    }
}
