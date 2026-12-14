// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using Zeroconf;

namespace BarUnleashed.Link.Discovery;

/// <summary>A bar announced over mDNS. One record per instance and transport (a bar may answer on USB and Wi-Fi).</summary>
public sealed record MdnsDeviceInfo(string InstanceName, string? DisplayName, IReadOnlyList<IPAddress> Addresses, int Port, TransportKind Transport)
{
    public const string InstancePrefix = "busybar-";

    /// <summary>Factory USB MAC parsed from the instance name, 12 lowercase hex digits, or null.</summary>
    public string? UsbMac => ParseMacFromInstance(InstanceName);

    public string Key => $"{InstanceName.ToLowerInvariant()}|{Transport}";

    public Uri BaseUri
    {
        get
        {
            var a = Addresses.FirstOrDefault(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? Addresses[0];
            var host = a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{a}]" : a.ToString();
            return new UriBuilder("http", host, Port <= 0 ? 80 : Port).Uri;
        }
    }

    public DeviceEndpoint ToEndpoint(string? token = null) => new(BaseUri, Transport)
    {
        Name = DisplayName,
        UsbMac = UsbMac,
        Token = Transport == TransportKind.Lan ? token : null,
    };

    public static bool IsBusyBarInstance(string? instanceName) =>
        instanceName is not null && instanceName.StartsWith(InstancePrefix, StringComparison.OrdinalIgnoreCase);

    public static string? ParseMacFromInstance(string instanceName)
    {
        if (!IsBusyBarInstance(instanceName)) return null;
        var rest = instanceName[InstancePrefix.Length..];
        var dot = rest.IndexOf('.');
        if (dot >= 0) rest = rest[..dot];
        return rest.Length == 12 ? MacAddressText.Normalize(rest) : null;
    }
}

public sealed class MdnsDeviceEventArgs(MdnsDeviceInfo device) : EventArgs
{
    public MdnsDeviceInfo Device { get; } = device;
}

public interface IMdnsBrowser : IAsyncDisposable
{
    event EventHandler<MdnsDeviceEventArgs>? DeviceFound;
    event EventHandler<MdnsDeviceEventArgs>? DeviceUpdated;
    event EventHandler<MdnsDeviceEventArgs>? DeviceLost;

    IReadOnlyCollection<MdnsDeviceInfo> Devices { get; }

    void Start();
    Task StopAsync();
}

/// <summary>Raw DNS-SD answer, independent of the mDNS library.</summary>
public sealed record MdnsServiceRecord(string InstanceName, IReadOnlyList<IPAddress> Addresses, int Port, IReadOnlyDictionary<string, string> Txt);

public interface IMdnsResolver
{
    Task<IReadOnlyList<MdnsServiceRecord>> BrowseAsync(string serviceType, TimeSpan scanTime, CancellationToken cancellationToken);
}

/// <summary>IMdnsResolver backed by the MIT licensed Zeroconf package.</summary>
public sealed class ZeroconfMdnsResolver : IMdnsResolver
{
    public async Task<IReadOnlyList<MdnsServiceRecord>> BrowseAsync(string serviceType, TimeSpan scanTime, CancellationToken cancellationToken)
    {
        var hosts = await ZeroconfResolver.ResolveAsync(serviceType, scanTime, retries: 1, retryDelayMilliseconds: 500, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var list = new List<MdnsServiceRecord>();
        foreach (var h in hosts)
        {
            var addresses = (h.IPAddresses ?? [])
                .Select(s => IPAddress.TryParse(s, out var a) ? a : null)
                .Where(a => a is not null)
                .Cast<IPAddress>()
                .ToArray();
            if (addresses.Length == 0) continue;
            foreach (var (_, svc) in h.Services ?? new Dictionary<string, IService>())
            {
                var txt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var set in svc.Properties ?? [])
                    foreach (var kv in set)
                        txt[kv.Key] = kv.Value;
                var instance = !string.IsNullOrEmpty(h.DisplayName) ? h.DisplayName : svc.Name;
                list.Add(new MdnsServiceRecord(instance, addresses, svc.Port, txt));
            }
        }
        return list;
    }
}

public sealed class MdnsBrowserOptions
{
    public const string HttpServiceType = "_http._tcp.local.";

    public TimeSpan ScanTime { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan ScanInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A device is reported lost after this many scans in a row without an answer.</summary>
    public int MissedScansBeforeLost { get; init; } = 3;

    public SynchronizationContext? EventContext { get; init; }
}

/// <summary>Browses _http._tcp periodically and keeps instances named busybar-*. Addresses in 10.0.4.0/24 are classified as USB.</summary>
public sealed class MdnsBrowser : IMdnsBrowser
{
    private readonly IMdnsResolver _resolver;
    private readonly MdnsBrowserOptions _options;
    private readonly object _gate = new();
    private readonly Dictionary<string, (MdnsDeviceInfo Info, int Missed)> _known = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public MdnsBrowser(IMdnsResolver? resolver = null, MdnsBrowserOptions? options = null)
    {
        _resolver = resolver ?? new ZeroconfMdnsResolver();
        _options = options ?? new MdnsBrowserOptions();
    }

    public event EventHandler<MdnsDeviceEventArgs>? DeviceFound;
    public event EventHandler<MdnsDeviceEventArgs>? DeviceUpdated;
    public event EventHandler<MdnsDeviceEventArgs>? DeviceLost;

    /// <summary>Raised when a scan fails (for example the mDNS port is blocked). Browsing continues.</summary>
    public event EventHandler<Exception>? ScanFailed;

    public IReadOnlyCollection<MdnsDeviceInfo> Devices
    {
        get { lock (_gate) return _known.Values.Select(v => v.Info).ToArray(); }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null && !_loop.IsCompleted) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => LoopAsync(token));
        }
    }

    public async Task StopAsync()
    {
        Task? loop;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            loop = _loop;
            cts = _cts;
            _loop = null;
            _cts = null;
        }
        if (cts is null) return;
        cts.Cancel();
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        cts.Dispose();
    }

    /// <summary>Run one browse and update the device list. Exposed for tests and for a manual refresh button.</summary>
    public async Task ScanOnceAsync(CancellationToken cancellationToken = default)
    {
        var records = await _resolver.BrowseAsync(MdnsBrowserOptions.HttpServiceType, _options.ScanTime, cancellationToken).ConfigureAwait(false);
        Apply(records);
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    internal void Apply(IReadOnlyList<MdnsServiceRecord> records)
    {
        var seen = new Dictionary<string, MdnsDeviceInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
        {
            if (!MdnsDeviceInfo.IsBusyBarInstance(r.InstanceName)) continue;
            var instance = TrimServiceSuffix(r.InstanceName);
            r.Txt.TryGetValue("name", out var displayName);
            foreach (var group in r.Addresses.GroupBy(a => UsbNetwork.IsUsbAddress(a) ? TransportKind.Usb : TransportKind.Lan))
            {
                var info = new MdnsDeviceInfo(instance, displayName, group.ToArray(), r.Port, group.Key);
                if (seen.TryGetValue(info.Key, out var existing))
                    info = info with { Addresses = existing.Addresses.Concat(info.Addresses).Distinct().ToArray() };
                seen[info.Key] = info;
            }
        }

        var found = new List<MdnsDeviceInfo>();
        var updated = new List<MdnsDeviceInfo>();
        var lost = new List<MdnsDeviceInfo>();
        lock (_gate)
        {
            foreach (var (key, info) in seen)
            {
                if (!_known.TryGetValue(key, out var old)) found.Add(info);
                else if (!SameInfo(old.Info, info)) updated.Add(info);
                _known[key] = (info, 0);
            }
            foreach (var key in _known.Keys.Where(k => !seen.ContainsKey(k)).ToArray())
            {
                var (info, missed) = _known[key];
                missed++;
                if (missed >= _options.MissedScansBeforeLost)
                {
                    _known.Remove(key);
                    lost.Add(info);
                }
                else
                {
                    _known[key] = (info, missed);
                }
            }
        }
        foreach (var d in found) Raise(DeviceFound, new MdnsDeviceEventArgs(d));
        foreach (var d in updated) Raise(DeviceUpdated, new MdnsDeviceEventArgs(d));
        foreach (var d in lost) Raise(DeviceLost, new MdnsDeviceEventArgs(d));
    }

    private static string TrimServiceSuffix(string name)
    {
        var i = name.IndexOf("._", StringComparison.Ordinal);
        return i > 0 ? name[..i] : name;
    }

    private static bool SameInfo(MdnsDeviceInfo a, MdnsDeviceInfo b) =>
        a.DisplayName == b.DisplayName && a.Port == b.Port && a.Addresses.SequenceEqual(b.Addresses);

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ScanOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Raise(ScanFailed, ex);
            }
            try
            {
                await Task.Delay(_options.ScanInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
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
        if (_options.EventContext is { } ctx) ctx.Post(_ => Invoke(), null);
        else Invoke();
    }
}
