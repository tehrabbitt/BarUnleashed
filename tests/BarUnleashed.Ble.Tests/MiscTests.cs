// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble.Tests;

public class MiscTests
{
    [Fact]
    public void Uuids_match_the_spec()
    {
        Assert.Equal(Guid.Parse("0000FFE1-0000-1000-8000-00805F9B34FB"), BleUuids.StreamTx);
        Assert.Equal(Guid.Parse("00002A25-0000-1000-8000-00805F9B34FB"), BleUuids.SerialNumber);
        Assert.Equal(Guid.Parse("0000308A-0000-1000-8000-00805F9B34FB"), BleUuids.AdvertisedService);
        Assert.Equal(237, BleConstants.MaxValueSize(240));
        Assert.Equal(237, BleConstants.MaxValueSize(517));
        Assert.Equal(20, BleConstants.MaxValueSize(23));
    }

    [Fact]
    public void Address_format_and_parse()
    {
        Assert.Equal("02:00:00:00:00:03", BleAddress.Format(0x020000000003));
        Assert.True(BleAddress.TryParse("02-00-00-00-00-03", out var a));
        Assert.Equal(0x020000000003UL, a);
        Assert.False(BleAddress.TryParse("nope", out _));
        Assert.Equal(new Uri("http://ble-020000000003.invalid/"), BleConnection.BaseAddressFor("02:00:00:00:00:03"));
        Assert.Equal(new Uri("http://ble-bar.invalid/"), BleConnection.BaseAddressFor("BluetoothLE#something"));
    }

    [Fact]
    public void Advertisement_flags()
    {
        var ad = new BleAdvertisement { Address = 1, CompanyIds = [0x0E29] };
        Assert.True(ad.IsPairingMode);
        Assert.True(ad.LooksLikeBusyBar);
        var bonded = new BleAdvertisement { Address = 1, ServiceUuids = [BleUuids.AdvertisedService] };
        Assert.False(bonded.IsPairingMode);
        Assert.True(bonded.LooksLikeBusyBar);
        Assert.False(new BleAdvertisement { Address = 1 }.LooksLikeBusyBar);
    }

    [Fact]
    public void Tracker_merges_scan_response_and_expires()
    {
        var time = new ManualTime();
        var tracker = new BleDeviceTracker(timeProvider: time) { ExpireAfter = TimeSpan.FromSeconds(10) };
        tracker.Observe(new BleAdvertisement { Address = 5, Name = "Ignored" });
        Assert.Empty(tracker.Bars);
        tracker.Observe(new BleAdvertisement { Address = 7, CompanyIds = [0x0E29], Rssi = -70 });
        tracker.Observe(new BleAdvertisement { Address = 7, Name = "Desk", IsScanResponse = true, Rssi = -60 });
        var bar = Assert.Single(tracker.Bars);
        Assert.Equal("Desk", bar.Name);
        Assert.True(bar.IsPairingMode);
        time.Advance(TimeSpan.FromSeconds(11));
        tracker.Expire();
        Assert.Empty(tracker.Bars);
    }

    [Fact]
    public void Every_error_kind_has_text()
    {
        foreach (var k in Enum.GetValues<BleErrorKind>())
            Assert.False(string.IsNullOrWhiteSpace(BleErrorText.For(k)));
    }

    [Fact]
    public async Task Subscription_hub_enables_once_and_disables_after_last()
    {
        var enabled = 0;
        var disabled = 0;
        var hub = new GattSubscriptionHub((_, _, _) => { enabled++; return Task.CompletedTask; }, _ => { disabled++; return Task.CompletedTask; });
        var got = 0;
        var a = await hub.AddAsync(BleCharacteristics.StreamTx, GattSubscriptionKind.Notify, _ => got++, default);
        var b = await hub.AddAsync(BleCharacteristics.StreamTx, GattSubscriptionKind.Notify, _ => got++, default);
        hub.Dispatch(BleCharacteristics.StreamTx, [1]);
        Assert.Equal(2, got);
        await a.DisposeAsync();
        Assert.Equal(0, disabled);
        await b.DisposeAsync();
        Assert.Equal((1, 1), (enabled, disabled));
        var c = await hub.AddAsync(BleCharacteristics.StreamTx, GattSubscriptionKind.Notify, _ => got++, default);
        hub.Clear();
        await c.DisposeAsync();
        Assert.Equal((2, 1), (enabled, disabled));
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
