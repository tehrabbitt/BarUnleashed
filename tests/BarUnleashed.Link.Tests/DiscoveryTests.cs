// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.Link.Tests;

public class UsbProbeTests
{
    private sealed class FakeAdapters(bool present) : INetworkAdapterSource
    {
        public bool Present { get; set; } = present;
        public bool HasAdapterInSubnet(IPAddress network, int prefixLength) => Present;
    }

    private static UsbProbeOptions Options(int port) => new()
    {
        DeviceAddress = IPAddress.Loopback,
        Port = port,
        ConnectTimeout = TimeSpan.FromMilliseconds(500),
        PollInterval = TimeSpan.FromMilliseconds(100),
    };

    [Fact]
    public async Task NoAdapter()
    {
        await using var probe = new UsbProbe(Options(1), new FakeAdapters(false));
        var s = await probe.ProbeOnceAsync();
        Assert.Equal(UsbProbeStatus.NoAdapter, s.Status);
        Assert.False(s.DriverMayBeMissing);
    }

    [Fact]
    public async Task AdapterButNoDevice_WhenPortClosed()
    {
        await using var probe = new UsbProbe(Options(StateStreamClientTests.GetFreePort()), new FakeAdapters(true));
        var s = await probe.ProbeOnceAsync();
        Assert.Equal(UsbProbeStatus.AdapterButNoDevice, s.Status);
        Assert.NotNull(s.Detail);
    }

    [Fact]
    public async Task Connected_WithIdentity()
    {
        await using var bar = await FakeBar.StartAsync();
        await using var probe = new UsbProbe(Options(bar.BaseUri.Port), new FakeAdapters(true));
        var s = await probe.ProbeOnceAsync();
        Assert.Equal(UsbProbeStatus.Connected, s.Status);
        Assert.Equal("TESTSERIAL0001", s.Device!.SerialNumber);
        Assert.Equal("29.1.0", s.Device.ApiVersion);
        Assert.Equal("020000000001", s.Device.UsbMac);
        Assert.Equal("BB.1", s.Device.Model);
        Assert.Equal("Test Bar", s.Device.Name);
        Assert.Equal(TransportKind.Usb, s.Endpoint!.Transport);
        Assert.Null(s.Endpoint.Token);
        Assert.Equal(bar.BaseUri.Port, s.Endpoint.BaseUri.Port);
        Assert.All(bar.Requests, r => Assert.EndsWith("token=-", r));
    }

    [Fact]
    public async Task HttpFailure_IsAdapterButNoDevice()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.ForceStatus = 503;
        await using var probe = new UsbProbe(Options(bar.BaseUri.Port), new FakeAdapters(true));
        var s = await probe.ProbeOnceAsync();
        Assert.Equal(UsbProbeStatus.AdapterButNoDevice, s.Status);
        Assert.Contains("503", s.Detail);
    }

    [Fact]
    public async Task Polling_RaisesTransitions()
    {
        await using var bar = await FakeBar.StartAsync();
        var adapters = new FakeAdapters(false);
        await using var probe = new UsbProbe(Options(bar.BaseUri.Port), adapters);
        var seen = new ConcurrentQueue<UsbProbeStatus>();
        probe.StateChanged += (_, s) => seen.Enqueue(s.Status);
        probe.Start();
        await WaitFor(() => seen.Contains(UsbProbeStatus.NoAdapter));
        adapters.Present = true;
        probe.Trigger();
        await WaitFor(() => seen.Contains(UsbProbeStatus.Connected));
        await probe.StopAsync();
        var order = seen.ToArray();
        Assert.Equal(UsbProbeStatus.NoAdapter, order[0]);
        Assert.Equal(UsbProbeStatus.Connected, order[^1]);
    }

    [Fact]
    public async Task RequireAdapterFalse_SkipsAdapterCheck()
    {
        await using var bar = await FakeBar.StartAsync();
        var o = Options(bar.BaseUri.Port);
        await using var probe = new UsbProbe(new UsbProbeOptions { DeviceAddress = o.DeviceAddress, Port = o.Port, RequireAdapter = false }, new FakeAdapters(false));
        Assert.Equal(UsbProbeStatus.Connected, (await probe.ProbeOnceAsync()).Status);
    }

    [Fact]
    public void Subnet_Classification()
    {
        Assert.True(UsbNetwork.IsUsbAddress(IPAddress.Parse("10.0.4.21")));
        Assert.True(UsbNetwork.IsUsbAddress(IPAddress.Parse("10.0.4.21").MapToIPv6()));
        Assert.False(UsbNetwork.IsUsbAddress(IPAddress.Parse("10.0.5.21")));
        Assert.False(UsbNetwork.IsUsbAddress(IPAddress.Parse("fe80::1")));
        Assert.True(UsbNetwork.IsInSubnet(IPAddress.Parse("192.168.17.200"), IPAddress.Parse("192.168.16.0"), 23));
    }

    internal static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(20);
        }
    }
}

public class ConnectionManagerTests
{
    private const string Serial = "TESTSERIAL0001";
    private const string Mac = "020000000001";

    private sealed class StubIdentifier : IDeviceIdentifier
    {
        public Dictionary<string, DeviceIdentity> ByHost { get; } = new();

        public Task<DeviceIdentity> IdentifyAsync(Uri baseUri, string? token, CancellationToken cancellationToken) =>
            ByHost.TryGetValue(baseUri.Host, out var id)
                ? Task.FromResult(id)
                : throw new DeviceIdentificationException("HTTP 403", HttpStatusCode.Forbidden);
    }

    private static DeviceEndpoint Usb() => new(new Uri("http://10.0.4.20"), TransportKind.Usb) { SerialNumber = Serial, UsbMac = Mac };

    [Fact]
    public void SameSerial_OverUsbAndLan_IsOneDevice_UsbPreferred()
    {
        using var cm = new ConnectionManager(new StubIdentifier());
        var connected = new List<KnownDevice>();
        cm.DeviceConnected += (_, e) => connected.Add(e.Device);

        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.50"), TransportKind.Lan) { SerialNumber = Serial, Token = "tok" });
        cm.AddOrUpdateEndpoint(Usb());

        var d = Assert.Single(cm.Devices);
        Assert.Equal(2, d.Endpoints.Count);
        Assert.Equal(TransportKind.Usb, d.Preferred.Transport);
        Assert.Equal(Serial, d.SerialNumber);
        Assert.Single(connected);
    }

    [Fact]
    public void UnidentifiedLan_JoinsByMac_ThenSwitchesAndDisconnects()
    {
        using var cm = new ConnectionManager(new StubIdentifier());
        var log = new List<string>();
        cm.DeviceConnected += (_, e) => log.Add("connect " + e.Device.Preferred.Transport);
        cm.DeviceDisconnected += (_, e) => log.Add("disconnect");
        cm.EndpointSwitched += (_, e) => log.Add($"switch {e.Previous.Transport}->{e.Current.Transport}");

        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.50"), TransportKind.Lan) { UsbMac = Mac, Name = "Desk" });
        Assert.Equal("mac:" + Mac, Assert.Single(cm.Devices).Key);

        cm.AddOrUpdateEndpoint(Usb());
        var d = Assert.Single(cm.Devices);
        Assert.Equal("serial:" + Serial.ToLowerInvariant(), d.Key);
        Assert.Equal("Desk", d.Name);

        cm.RemoveEndpoint(new Uri("http://10.0.4.20"));
        Assert.Equal(TransportKind.Lan, Assert.Single(cm.Devices).Preferred.Transport);

        cm.RemoveEndpoint(new Uri("http://192.0.2.50/"));
        Assert.Empty(cm.Devices);

        Assert.Equal(["connect Lan", "switch Lan->Usb", "switch Usb->Lan", "disconnect"], log);
    }

    [Fact]
    public void DifferentSerials_AreDifferentDevices_EvenWithSameMac()
    {
        using var cm = new ConnectionManager(new StubIdentifier());
        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.50"), TransportKind.Lan) { SerialNumber = "TESTSERIAL0001", UsbMac = Mac });
        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.51"), TransportKind.Lan) { SerialNumber = "TESTSERIAL0002", UsbMac = Mac });
        Assert.Equal(2, cm.Devices.Count);
    }

    [Fact]
    public void UpdatingEndpoint_KeepsKnownFields()
    {
        using var cm = new ConnectionManager(new StubIdentifier());
        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.50"), TransportKind.Lan) { SerialNumber = Serial, Token = "s3cr3tvalue" });
        cm.AddOrUpdateEndpoint(new DeviceEndpoint(new Uri("http://192.0.2.50"), TransportKind.Lan) { Name = "Renamed" });
        var ep = Assert.Single(Assert.Single(cm.Devices).Endpoints);
        Assert.Equal(Serial, ep.SerialNumber);
        Assert.Equal("s3cr3tvalue", ep.Token);
        Assert.Equal("Renamed", ep.Name);
        Assert.DoesNotContain("s3cr3tvalue", ep.ToString());
    }

    [Fact]
    public async Task AddManual_IdentifiesAndMerges()
    {
        var ident = new StubIdentifier();
        ident.ByHost["192.0.2.60"] = new DeviceIdentity(Serial, "29.1.0", Mac);
        using var cm = new ConnectionManager(ident);
        cm.AddOrUpdateEndpoint(Usb());
        var ep = await cm.AddManualEndpointAsync("192.0.2.60", "secret");
        Assert.Equal(Serial, ep.SerialNumber);
        Assert.Equal("secret", ep.Token);
        Assert.Equal(2, Assert.Single(cm.Devices).Endpoints.Count);

        await Assert.ThrowsAsync<ArgumentException>(() => cm.AddManualEndpointAsync("http://x/y", null));
        await Assert.ThrowsAsync<DeviceIdentificationException>(() => cm.AddManualEndpointAsync("192.0.2.61", null));
    }

    [Fact]
    public async Task AttachToMdnsAndUsbProbe()
    {
        var ident = new StubIdentifier();
        ident.ByHost["192.0.2.70"] = new DeviceIdentity(Serial, "29.1.0", Mac);
        using var cm = new ConnectionManager(ident);
        var resolver = new FakeResolver();
        resolver.Records.Add(new MdnsServiceRecord("busybar-" + Mac, [IPAddress.Parse("192.0.2.70")], 80, new Dictionary<string, string> { ["name"] = "Desk" }));
        await using var browser = new MdnsBrowser(resolver);
        await browser.ScanOnceAsync();
        cm.Attach(browser, _ => "tok");

        await UsbProbeTests.WaitFor(() => cm.Devices.Count == 1 && cm.Devices[0].SerialNumber == Serial);
        var d = cm.Devices[0];
        Assert.Equal("Desk", d.Name);
        Assert.Equal("tok", d.Preferred.Token);

        await using var bar = await FakeBar.StartAsync();
        bar.UsbMac = "02-00-00-00-00-01";
        await using var probe = new UsbProbe(new UsbProbeOptions { DeviceAddress = IPAddress.Loopback, Port = bar.BaseUri.Port, RequireAdapter = false, PollInterval = TimeSpan.FromMilliseconds(100) });
        cm.Attach(probe);
        probe.Start();
        await UsbProbeTests.WaitFor(() => cm.Devices.Count == 1 && cm.Devices[0].HasUsb);
        Assert.Equal(TransportKind.Usb, cm.Devices[0].Preferred.Transport);
    }
}

internal sealed class FakeResolver : IMdnsResolver
{
    public List<MdnsServiceRecord> Records { get; } = [];

    public Task<IReadOnlyList<MdnsServiceRecord>> BrowseAsync(string serviceType, TimeSpan scanTime, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MdnsServiceRecord>>(Records.ToArray());
}

public class MdnsBrowserTests
{
    private static readonly Dictionary<string, string> NoTxt = new();

    [Fact]
    public async Task FiltersByPrefix_ClassifiesUsb_SplitsByTransport()
    {
        var r = new FakeResolver();
        r.Records.Add(new MdnsServiceRecord("printer-1", [IPAddress.Parse("192.0.2.9")], 80, NoTxt));
        r.Records.Add(new MdnsServiceRecord("busybar-020000000001._http._tcp.local", [IPAddress.Parse("10.0.4.20"), IPAddress.Parse("192.0.2.20")], 80,
            new Dictionary<string, string> { ["name"] = "Desk", ["path"] = "/" }));
        await using var b = new MdnsBrowser(r);
        var found = new List<MdnsDeviceInfo>();
        b.DeviceFound += (_, e) => found.Add(e.Device);
        await b.ScanOnceAsync();

        Assert.Equal(2, found.Count);
        var usb = found.Single(d => d.Transport == Discovery.TransportKind.Usb);
        var lan = found.Single(d => d.Transport == Discovery.TransportKind.Lan);
        Assert.Equal("busybar-020000000001", usb.InstanceName);
        Assert.Equal("Desk", lan.DisplayName);
        Assert.Equal("020000000001", lan.UsbMac);
        Assert.Equal(new Uri("http://192.0.2.20/"), lan.BaseUri);
        Assert.Null(usb.ToEndpoint("tok").Token);
        Assert.Equal("tok", lan.ToEndpoint("tok").Token);
    }

    [Fact]
    public async Task LostAfterMissedScans_UpdatedOnChange()
    {
        var r = new FakeResolver();
        r.Records.Add(new MdnsServiceRecord("busybar-020000000002", [IPAddress.Parse("192.0.2.30")], 80, new Dictionary<string, string> { ["name"] = "A" }));
        await using var b = new MdnsBrowser(r, new MdnsBrowserOptions { MissedScansBeforeLost = 2 });
        var log = new List<string>();
        b.DeviceFound += (_, e) => log.Add("found");
        b.DeviceUpdated += (_, e) => log.Add("updated " + e.Device.DisplayName);
        b.DeviceLost += (_, e) => log.Add("lost");

        await b.ScanOnceAsync();
        r.Records[0] = r.Records[0] with { Txt = new Dictionary<string, string> { ["name"] = "B" } };
        await b.ScanOnceAsync();
        r.Records.Clear();
        await b.ScanOnceAsync();
        Assert.Single(b.Devices);
        await b.ScanOnceAsync();
        Assert.Empty(b.Devices);
        Assert.Equal(["found", "updated B", "lost"], log);
    }

    [Theory]
    [InlineData("busybar-020000000009", "020000000009")]
    [InlineData("BusyBar-020000000009.local", "020000000009")]
    [InlineData("busybar-short", null)]
    [InlineData("other-020000000009", null)]
    public void MacFromInstance(string instance, string? mac) => Assert.Equal(mac, MdnsDeviceInfo.ParseMacFromInstance(instance));
}

public class EndpointValidatorTests
{
    [Theory]
    [InlineData("192.0.2.5", "http://192.0.2.5/", TransportKind.Lan)]
    [InlineData(" 10.0.4.20 ", "http://10.0.4.20/", TransportKind.Usb)]
    [InlineData("busybar.local", "http://busybar.local/", TransportKind.Lan)]
    [InlineData("http://192.0.2.5:8080", "http://192.0.2.5:8080/", TransportKind.Lan)]
    [InlineData("http://desk-bar.lan/", "http://desk-bar.lan/", TransportKind.Lan)]
    [InlineData("desk-bar:8081", "http://desk-bar:8081/", TransportKind.Lan)]
    [InlineData("fe80::1", "http://[fe80::1]/", TransportKind.Lan)]
    [InlineData("[2001:db8::5]", "http://[2001:db8::5]/", TransportKind.Lan)]
    public void Valid(string input, string expected, TransportKind kind)
    {
        var r = EndpointValidator.Parse(input);
        Assert.True(r.IsValid, r.Error);
        Assert.Equal(expected, r.BaseUri!.ToString());
        Assert.Equal(kind, r.Transport);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://192.0.2.5")]
    [InlineData("ftp://host")]
    [InlineData("http://host/api")]
    [InlineData("host/api")]
    [InlineData("user@host")]
    [InlineData("two words")]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("239.1.1.1")]
    [InlineData("bad_host!")]
    public void Invalid(string input)
    {
        var r = EndpointValidator.Parse(input);
        Assert.False(r.IsValid);
        Assert.False(string.IsNullOrEmpty(r.Error));
    }
}
