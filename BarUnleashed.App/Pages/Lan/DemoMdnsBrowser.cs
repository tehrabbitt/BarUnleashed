// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Pages.Lan;

/// <summary>Fixed mDNS answers for screenshots and manual testing with the simulator, which has no mDNS. Documentation addresses only.</summary>
public sealed class DemoMdnsBrowser(IReadOnlyCollection<MdnsDeviceInfo> devices) : IMdnsBrowser
{
    public static DemoMdnsBrowser Sample() => new(
    [
        new MdnsDeviceInfo("busybar-0200000000a1", "Studio Bar", [IPAddress.Parse("192.0.2.41")], 80, TransportKind.Lan),
        new MdnsDeviceInfo("busybar-0200000000b2", "Front Desk", [IPAddress.Parse("192.0.2.57")], 80, TransportKind.Lan),
    ]);

    public event EventHandler<MdnsDeviceEventArgs>? DeviceFound;
    public event EventHandler<MdnsDeviceEventArgs>? DeviceUpdated { add { } remove { } }
    public event EventHandler<MdnsDeviceEventArgs>? DeviceLost { add { } remove { } }

    public IReadOnlyCollection<MdnsDeviceInfo> Devices { get; } = devices;

    public void Start()
    {
        foreach (var d in Devices) DeviceFound?.Invoke(this, new MdnsDeviceEventArgs(d));
    }

    public Task StopAsync() => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
