// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Link.Discovery;

/// <summary>One physical bar with every endpoint it is currently reachable on.</summary>
public sealed record KnownDevice(string Key, string? SerialNumber, string? Name, string? UsbMac, IReadOnlyList<DeviceEndpoint> Endpoints)
{
    /// <summary>USB first, then identified LAN endpoints, then the most recently seen.</summary>
    public DeviceEndpoint Preferred => Endpoints[0];

    public bool HasUsb => Endpoints.Any(e => e.Transport == TransportKind.Usb);
}

public sealed class DeviceEventArgs(KnownDevice device) : EventArgs
{
    public KnownDevice Device { get; } = device;
}

public sealed class EndpointSwitchedEventArgs(KnownDevice device, DeviceEndpoint previous, DeviceEndpoint current) : EventArgs
{
    public KnownDevice Device { get; } = device;
    public DeviceEndpoint Previous { get; } = previous;
    public DeviceEndpoint Current { get; } = current;
}

/// <summary>
/// Collects endpoints from USB probing, mDNS and manual entry, groups them into devices by serial number
/// (or factory USB MAC when the serial is not known yet), and picks the best endpoint per device.
/// </summary>
public sealed class ConnectionManager : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DeviceEndpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly IDeviceIdentifier _identifier;
    private readonly bool _ownsIdentifier;
    private readonly SynchronizationContext? _eventContext;
    private readonly List<Action> _detach = [];
    private IReadOnlyList<KnownDevice> _devices = [];
    private bool _disposed;

    public ConnectionManager(IDeviceIdentifier? identifier = null, SynchronizationContext? eventContext = null)
    {
        if (identifier is null)
        {
            _identifier = new HttpDeviceIdentifier();
            _ownsIdentifier = true;
        }
        else
        {
            _identifier = identifier;
        }
        _eventContext = eventContext;
    }

    public event EventHandler<DeviceEventArgs>? DeviceConnected;
    public event EventHandler<DeviceEventArgs>? DeviceDisconnected;
    public event EventHandler<EndpointSwitchedEventArgs>? EndpointSwitched;

    /// <summary>Raised after any change to the device list, including name or endpoint list changes.</summary>
    public event EventHandler<IReadOnlyList<KnownDevice>>? DevicesChanged;

    public IReadOnlyList<KnownDevice> Devices
    {
        get { lock (_gate) return _devices; }
    }

    public KnownDevice? FindBySerial(string serialNumber) =>
        Devices.FirstOrDefault(d => string.Equals(d.SerialNumber, serialNumber, StringComparison.OrdinalIgnoreCase));

    public void AddOrUpdateEndpoint(DeviceEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        Mutate(eps =>
        {
            if (eps.TryGetValue(endpoint.Key, out var old))
            {
                endpoint = endpoint with
                {
                    SerialNumber = endpoint.SerialNumber ?? old.SerialNumber,
                    UsbMac = endpoint.UsbMac ?? old.UsbMac,
                    Name = endpoint.Name ?? old.Name,
                    ApiVersion = endpoint.ApiVersion ?? old.ApiVersion,
                    Token = endpoint.Token ?? old.Token,
                };
            }
            eps[endpoint.Key] = endpoint;
        });
    }

    public bool RemoveEndpoint(Uri baseUri)
    {
        var removed = false;
        Mutate(eps => removed = eps.Remove(DeviceEndpoint.EndpointKey(baseUri)));
        return removed;
    }

    public void RemoveEndpoints(TransportKind transport)
    {
        Mutate(eps =>
        {
            foreach (var k in eps.Where(kv => kv.Value.Transport == transport).Select(kv => kv.Key).ToArray()) eps.Remove(k);
        });
    }

    /// <summary>Validate, identify and add a user typed address. Throws on invalid input or when the bar cannot be identified.</summary>
    public async Task<DeviceEndpoint> AddManualEndpointAsync(string hostOrIp, string? token, CancellationToken cancellationToken = default)
    {
        var parsed = EndpointValidator.Parse(hostOrIp);
        if (!parsed.IsValid) throw new ArgumentException(parsed.Error, nameof(hostOrIp));
        var effectiveToken = parsed.Transport == TransportKind.Lan ? token : null;
        var id = await _identifier.IdentifyAsync(parsed.BaseUri!, effectiveToken, cancellationToken).ConfigureAwait(false);
        var ep = new DeviceEndpoint(parsed.BaseUri!, parsed.Transport) { Token = effectiveToken }.WithIdentity(id);
        AddOrUpdateEndpoint(ep);
        return ep;
    }

    /// <summary>Identify an endpoint that has no serial yet (for example from mDNS) and update it.</summary>
    public async Task<DeviceEndpoint?> TryIdentifyAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        try
        {
            var token = endpoint.Transport == TransportKind.Lan ? endpoint.Token : null;
            var id = await _identifier.IdentifyAsync(endpoint.BaseUri, token, cancellationToken).ConfigureAwait(false);
            var ep = endpoint.WithIdentity(id) with { LastSeen = DateTimeOffset.UtcNow };
            lock (_gate)
            {
                if (!_endpoints.ContainsKey(ep.Key)) return ep;
            }
            AddOrUpdateEndpoint(ep);
            return ep;
        }
        catch (DeviceIdentificationException)
        {
            return null;
        }
    }

    /// <summary>Follow a UsbProbe: add the USB endpoint while connected, remove it otherwise.</summary>
    public void Attach(UsbProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var usbKey = DeviceEndpoint.EndpointKey(probe.Options.BaseUri);
        void Handler(object? s, UsbProbeState st)
        {
            if (st is { Status: UsbProbeStatus.Connected, Endpoint: { } ep }) AddOrUpdateEndpoint(ep);
            else Mutate(eps => eps.Remove(usbKey));
        }
        probe.StateChanged += Handler;
        lock (_gate) _detach.Add(() => probe.StateChanged -= Handler);
        Handler(probe, probe.State);
    }

    /// <summary>Follow an mDNS browser. tokenProvider returns the stored LAN token for an instance, if any.</summary>
    public void Attach(IMdnsBrowser browser, Func<MdnsDeviceInfo, string?>? tokenProvider = null, bool identify = true)
    {
        ArgumentNullException.ThrowIfNull(browser);
        void Upsert(object? s, MdnsDeviceEventArgs e)
        {
            var ep = e.Device.ToEndpoint(tokenProvider?.Invoke(e.Device));
            AddOrUpdateEndpoint(ep);
            if (identify) _ = TryIdentifyAsync(ep);
        }
        void Lost(object? s, MdnsDeviceEventArgs e) => RemoveEndpoint(e.Device.BaseUri);
        browser.DeviceFound += Upsert;
        browser.DeviceUpdated += Upsert;
        browser.DeviceLost += Lost;
        lock (_gate)
        {
            _detach.Add(() =>
            {
                browser.DeviceFound -= Upsert;
                browser.DeviceUpdated -= Upsert;
                browser.DeviceLost -= Lost;
            });
        }
        foreach (var d in browser.Devices) Upsert(browser, new MdnsDeviceEventArgs(d));
    }

    public void Dispose()
    {
        Action[] detach;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            detach = _detach.ToArray();
            _detach.Clear();
        }
        foreach (var d in detach) d();
        if (_ownsIdentifier && _identifier is IDisposable disp) disp.Dispose();
    }

    internal static IReadOnlyList<KnownDevice> Group(IEnumerable<DeviceEndpoint> endpoints)
    {
        var list = endpoints.ToList();
        var parent = Enumerable.Range(0, list.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Union(int a, int b) => parent[Find(a)] = Find(b);

        for (var i = 0; i < list.Count; i++)
        for (var j = i + 1; j < list.Count; j++)
        {
            var a = list[i];
            var b = list[j];
            var sameSerial = a.SerialNumber is not null && b.SerialNumber is not null
                && string.Equals(a.SerialNumber, b.SerialNumber, StringComparison.OrdinalIgnoreCase);
            var serialConflict = a.SerialNumber is not null && b.SerialNumber is not null && !sameSerial;
            var sameMac = a.UsbMac is not null && b.UsbMac is not null && string.Equals(a.UsbMac, b.UsbMac, StringComparison.OrdinalIgnoreCase);
            if (sameSerial || (sameMac && !serialConflict)) Union(i, j);
        }

        return list
            .Select((e, i) => (e, root: Find(i)))
            .GroupBy(x => x.root)
            .Select(g =>
            {
                var eps = g.Select(x => x.e)
                    .OrderBy(e => e.Transport switch { TransportKind.Usb => 0, TransportKind.Lan => 1, _ => 2 })
                    .ThenBy(e => e.IsIdentified ? 0 : 1)
                    .ThenByDescending(e => e.LastSeen)
                    .ThenBy(e => e.Key, StringComparer.Ordinal)
                    .ToArray();
                var serial = eps.Select(e => e.SerialNumber).FirstOrDefault(s => s is not null);
                var mac = eps.Select(e => e.UsbMac).FirstOrDefault(s => s is not null);
                var name = eps.Select(e => e.Name).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                var key = serial is not null ? "serial:" + serial.ToLowerInvariant()
                    : mac is not null ? "mac:" + mac
                    : "endpoint:" + eps[0].Key;
                return new KnownDevice(key, serial, name, mac, eps);
            })
            .OrderBy(d => d.Key, StringComparer.Ordinal)
            .ToArray();
    }

    private void Mutate(Action<Dictionary<string, DeviceEndpoint>> change)
    {
        List<Action> events = [];
        IReadOnlyList<KnownDevice> now;
        lock (_gate)
        {
            if (_disposed) return;
            change(_endpoints);
            var before = _devices;
            now = Group(_endpoints.Values);
            _devices = now;

            var matchedOld = new HashSet<KnownDevice>(ReferenceEqualityComparer.Instance);
            foreach (var d in now)
            {
                var prev = before.FirstOrDefault(o => o.Key == d.Key)
                    ?? before.FirstOrDefault(o => !matchedOld.Contains(o) && o.Endpoints.Any(oe => d.Endpoints.Any(ne => ne.Key == oe.Key)));
                if (prev is null)
                {
                    events.Add(() => Raise(DeviceConnected, new DeviceEventArgs(d)));
                    continue;
                }
                matchedOld.Add(prev);
                if (prev.Preferred.Key != d.Preferred.Key)
                {
                    var p = prev.Preferred;
                    events.Add(() => Raise(EndpointSwitched, new EndpointSwitchedEventArgs(d, p, d.Preferred)));
                }
            }
            foreach (var o in before.Where(o => !matchedOld.Contains(o)))
                events.Add(() => Raise(DeviceDisconnected, new DeviceEventArgs(o)));
            if (!before.SequenceEqual(now, KnownDeviceComparer.Instance))
                events.Add(() => Raise(DevicesChanged, now));
        }
        foreach (var e in events) e();
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null) return;
        void Invoke()
        {
            foreach (var d in handler.GetInvocationList())
            {
                try { ((EventHandler<T>)d)(this, args); }
                catch { }
            }
        }
        if (_eventContext is { } ctx) ctx.Post(_ => Invoke(), null);
        else Invoke();
    }

    private sealed class KnownDeviceComparer : IEqualityComparer<KnownDevice>
    {
        public static readonly KnownDeviceComparer Instance = new();

        public bool Equals(KnownDevice? x, KnownDevice? y) =>
            x is not null && y is not null && x.Key == y.Key && x.Name == y.Name
            && x.Endpoints.Select(e => e with { LastSeen = default }).SequenceEqual(y.Endpoints.Select(e => e with { LastSeen = default }));

        public int GetHashCode(KnownDevice obj) => obj.Key.GetHashCode(StringComparison.Ordinal);
    }
}
