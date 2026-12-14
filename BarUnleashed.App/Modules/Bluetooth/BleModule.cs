// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Pages;
using BarUnleashed.App.Pages.Bluetooth;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Modules.Bluetooth;

/// <summary>Bluetooth transport: WinRT on Windows builds, the simulated bar with --sim, otherwise an unsupported state.</summary>
public sealed class BleModule : IAppModule
{
    private BleService? _ble;

    public string Id => "ble";

    public void Initialize(AppServices services)
    {
        var simUrl = Program.Simulator?.Url is { } u ? new Uri(u) : null;
        var pdu = services.Options.Demo == BluetoothDemo.Truncated ? 185 : (int?)null;
        var (platform, kind) = BleService.PickPlatform(services.Options, simUrl, pdu);
        _ble = new BleService(services, platform, kind);
        services.Add(_ble);
        services.Session.AddTransportFactory(_ble.CreateTransport);
    }

    public IEnumerable<PageDescriptor> Pages => [BluetoothPage.Descriptor];

    public async Task StartAsync(CancellationToken ct)
    {
        if (_ble is null) return;
        await _ble.RefreshAsync(ct);
        await _ble.AutoConnectAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_ble is not null) await _ble.DisposeAsync();
    }
}
