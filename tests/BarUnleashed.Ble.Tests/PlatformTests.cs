// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Ble.Testing;
using BarUnleashed.Simulator;

namespace BarUnleashed.Ble.Tests;

public class PlatformTests
{
    [Theory]
    [InlineData("Paired", null, null)]
    [InlineData("AlreadyPaired", null, null)]
    [InlineData("PairingCanceled", null, BleErrorKind.PairingCanceled)]
    [InlineData("AccessDenied", null, BleErrorKind.AccessDenied)]
    [InlineData("RemoteDeviceHasAssociation", null, BleErrorKind.BondedToAnotherHost)]
    [InlineData("AuthenticationFailure", true, BleErrorKind.PairingRejected)]
    [InlineData("AuthenticationFailure", false, BleErrorKind.BondedToAnotherHost)]
    [InlineData("ConnectionRejected", null, BleErrorKind.PairingRejected)]
    [InlineData("NotReadyToPair", null, BleErrorKind.Unreachable)]
    [InlineData("NotReadyToPair", false, BleErrorKind.BondedToAnotherHost)]
    [InlineData("Failed", null, BleErrorKind.Unknown)]
    public void Pairing_status_mapping(string status, bool? pairingMode, BleErrorKind? expected) =>
        Assert.Equal(expected, BlePlatformErrors.FromPairingStatus(status, pairingMode));

    [Theory]
    [InlineData("Success", null, null)]
    [InlineData("Unreachable", null, BleErrorKind.Unreachable)]
    [InlineData("AccessDenied", null, BleErrorKind.AccessDenied)]
    [InlineData("ProtocolError", (byte)0x0F, BleErrorKind.NotPaired)]
    [InlineData("ProtocolError", (byte)0x05, BleErrorKind.NotPaired)]
    [InlineData("ProtocolError", (byte)0x0E, BleErrorKind.ProtocolError)]
    public void Gatt_status_mapping(string status, byte? att, BleErrorKind? expected) =>
        Assert.Equal(expected, BlePlatformErrors.FromGattStatus(status, att));

    [Fact]
    public void Hresult_and_watcher_mapping()
    {
        Assert.Equal(BleErrorKind.AccessDenied, BlePlatformErrors.FromHResult(BlePlatformErrors.EAccessDenied));
        Assert.Equal(BleErrorKind.LinkLost, BlePlatformErrors.FromHResult(BlePlatformErrors.RoEClosed));
        Assert.Equal(BleErrorKind.Unreachable, BlePlatformErrors.FromHResult(BlePlatformErrors.ErrorDeviceNotConnected));
        Assert.Equal(BleErrorKind.NotPaired, BlePlatformErrors.FromHResult(BlePlatformErrors.AttInsufficientEncryption));
        Assert.Equal(BleErrorKind.Unknown, BlePlatformErrors.FromHResult(1234));
        Assert.Null(BlePlatformErrors.FromWatcherError("Success"));
        Assert.Equal(BleErrorKind.RadioOff, BlePlatformErrors.FromWatcherError("RadioNotAvailable"));
        Assert.Equal(BleErrorKind.AccessDenied, BlePlatformErrors.FromWatcherError("DisabledByUser"));
        Assert.Equal(BleErrorKind.NoAdapter, BlePlatformErrors.FromAdapterState(BleAdapterState.NoAdapter));
    }

    [Fact]
    public async Task Simulated_platform_pairs_connects_and_talks()
    {
        await using var sim = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0", Transport = "usb" });
        IBlePlatform platform = new SimulatedBlePlatform(new Uri(sim.Url));
        Assert.Equal(BleAdapterState.Ready, await platform.GetAdapterStateAsync());
        Assert.Empty(await platform.ListPairedBarsAsync());

        await using var scanner = platform.CreateScanner();
        var tracker = new BleDeviceTracker();
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
            await tracker.RunAsync(scanner, cts.Token);
        var found = Assert.Single(tracker.Bars);

        await platform.PairAsync(found.Address, found.IsPairingMode);
        var paired = Assert.Single(await platform.ListPairedBarsAsync());

        await using var link = platform.CreateLink(paired.Address);
        await using var conn = new BleConnection(link);
        var info = await conn.ConnectAsync();
        Assert.Equal("SIM0000000000001", info.SerialNumber);
        using var http = new BleDeviceTransport(conn).CreateHttpClient();
        Assert.Contains("api_semver", await http.GetStringAsync("/api/version"));
        await platform.UnpairAsync(paired.Address);
        Assert.Empty(await platform.ListPairedBarsAsync());
    }
}
