// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Text;
using BarUnleashed.App;
using BarUnleashed.App.Modules.Automation;
using BarUnleashed.App.Modules.Bluetooth;
using BarUnleashed.App.Services;
using BarUnleashed.Ble;
using BarUnleashed.Ble.Testing;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Simulator;

namespace BarUnleashed.App.Tests;

/// <summary>The Bluetooth and Automation modules wired into the real app services, against the in-process simulator.</summary>
[Collection("app-services")]
public class ModuleWiringTests
{
    private static async Task<bool> WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string TempSettings() => Path.Combine(Path.GetTempPath(), $"bu-modules-{Guid.NewGuid():N}.json");

    [Fact]
    public async Task Posting_to_the_notification_api_draws_on_the_simulated_bar()
    {
        await using var sim = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0" });
        Program.Simulator = null;
        var settingsPath = TempSettings();
        var services = AppServices.Create(new AppOptions { SettingsPath = settingsPath }, DeviceSession.SimulatorProbe(new Uri(sim.Url)));
        try
        {
            var automation = services.Get<AutomationService>();
            services.Session.Start();
            await services.StartModulesAsync(CancellationToken.None);
            Assert.True(await WaitFor(() => services.Session.IsConnected, TimeSpan.FromSeconds(15)), "session did not connect");

            var port = FreePort();
            await automation.UpdateAsync(s => { s.Server.Enabled = true; s.Server.Port = port; });
            Assert.True(automation.HasToken);
            Assert.True(await WaitFor(() => automation.Host.GetHealth().ServerRunning, TimeSpan.FromSeconds(5)));

            using var http = new HttpClient();
            var body = new StringContent("{\"id\":\"wiring\",\"title\":\"CI\",\"text\":\"All tests passed\",\"icon\":\"check\",\"duration\":30}", Encoding.UTF8, "application/json");
            var response = await http.PostAsync($"http://127.0.0.1:{port}/v1/notify", body);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            bool Drawn()
            {
                lock (sim.State.Sync)
                    return sim.State.Draw.Active && sim.State.Draw.AppName == "barunleashed"
                        && sim.State.Draw.Elements.Values.Any(e => e.Raw.ToJsonString().Contains("All tests passed", StringComparison.Ordinal));
            }
            Assert.True(await WaitFor(Drawn, TimeSpan.FromSeconds(10)), "nothing was drawn on the simulated bar");
        }
        finally
        {
            await services.DisposeAsync();
            File.Delete(settingsPath);
        }
    }

    [Fact]
    public async Task Bluetooth_module_connects_the_simulated_bar_as_a_ble_session()
    {
        await using var sim = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0" });
        Program.Simulator = sim;
        var settingsPath = TempSettings();
        var noUsb = new UsbProbeOptions { DeviceAddress = IPAddress.Loopback, Port = 9, RequireAdapter = false, PollInterval = TimeSpan.FromSeconds(1) };
        var services = AppServices.Create(new AppOptions { Simulator = true, SettingsPath = settingsPath }, noUsb);
        try
        {
            var ble = services.Get<BleService>();
            Assert.Equal(BlePlatformKind.Simulated, ble.Kind);
            services.Session.Start();
            await services.StartModulesAsync(CancellationToken.None);
            Assert.Equal(BleAdapterState.Ready, ble.AdapterState);

            var bar = new DiscoveredBar(SimulatedBlePlatform.SimulatedAddress, "BUSY Bar SIM", -50, true, DateTimeOffset.UtcNow);
            Assert.True(await ble.PairAndConnectAsync(bar), $"connect failed: {ble.LastError}");
            Assert.Single(ble.Paired);

            Assert.True(await WaitFor(() => services.Session.IsConnected, TimeSpan.FromSeconds(30)), "session did not connect over Bluetooth");
            Assert.Equal(TransportKind.Ble, services.Session.Endpoint!.Transport);
            Assert.True(services.Session.IsBle);
            Assert.False(services.Session.CanUploadFirmware);

            var name = await services.Session.RunAsync((c, ct) => c.Name.GetAsync(ct), toastErrors: false);
            Assert.NotNull(name);

            await ble.DisconnectAsync();
            Assert.True(await WaitFor(() => !services.Session.IsConnected, TimeSpan.FromSeconds(10)));
        }
        finally
        {
            Program.Simulator = null;
            await services.DisposeAsync();
            File.Delete(settingsPath);
        }
    }
}
