// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BarUnleashed.Link.Discovery;

public enum UsbProbeStatus
{
    Unknown,
    /// <summary>No network adapter with an address in the USB subnet.</summary>
    NoAdapter,
    /// <summary>The adapter exists but the bar does not answer (booting, unplugged mid-way, or HTTP failed).</summary>
    AdapterButNoDevice,
    Connected,
}

public sealed record UsbProbeState(UsbProbeStatus Status)
{
    /// <summary>True on Windows builds known to lack the in-box CDC-NCM driver (before Windows 10 2004).</summary>
    public bool DriverMayBeMissing { get; init; }

    public DeviceEndpoint? Endpoint { get; init; }

    public DeviceIdentity? Device { get; init; }

    /// <summary>Short technical reason for the last non-connected result.</summary>
    public string? Detail { get; init; }

    public static UsbProbeState Unknown { get; } = new(UsbProbeStatus.Unknown);
}

public interface INetworkAdapterSource
{
    bool HasAdapterInSubnet(IPAddress network, int prefixLength);
}

public sealed class SystemNetworkAdapterSource : INetworkAdapterSource
{
    public bool HasAdapterInSubnet(IPAddress network, int prefixLength)
    {
        NetworkInterface[] all;
        try
        {
            all = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return false;
        }
        foreach (var nic in all)
        {
            if (nic.OperationalStatus is not (OperationalStatus.Up or OperationalStatus.Unknown)) continue;
            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }
            foreach (var ua in props.UnicastAddresses)
                if (UsbNetwork.IsInSubnet(ua.Address, network, prefixLength)) return true;
        }
        return false;
    }
}

public sealed class UsbProbeOptions
{
    public IPAddress DeviceAddress { get; init; } = UsbNetwork.DefaultDeviceAddress;
    public int Port { get; init; } = UsbNetwork.DefaultPort;
    public IPAddress AdapterNetwork { get; init; } = UsbNetwork.Subnet;
    public int AdapterPrefixLength { get; init; } = UsbNetwork.SubnetPrefixLength;

    /// <summary>Skip the adapter check (for the simulator on loopback).</summary>
    public bool RequireAdapter { get; init; } = true;

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan HttpTimeout { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>If set, StateChanged is posted to this context. Otherwise it runs on a pool thread.</summary>
    public SynchronizationContext? EventContext { get; init; }

    public Uri BaseUri => new UriBuilder("http", DeviceAddress.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{DeviceAddress}]" : DeviceAddress.ToString(), Port).Uri;
}

/// <summary>
/// Detects a bar on the USB network link: adapter in 10.0.4.0/24, TCP connect to 10.0.4.20:80, then
/// GET /api/version and /api/status/device. Polls and also reacts to network address changes.
/// </summary>
public sealed class UsbProbe : IAsyncDisposable
{
    private readonly UsbProbeOptions _options;
    private readonly INetworkAdapterSource _adapters;
    private readonly IDeviceIdentifier _identifier;
    private readonly bool _ownsIdentifier;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private UsbProbeState _state = UsbProbeState.Unknown;

    public UsbProbe(UsbProbeOptions? options = null, INetworkAdapterSource? adapters = null, IDeviceIdentifier? identifier = null)
    {
        _options = options ?? new UsbProbeOptions();
        _adapters = adapters ?? new SystemNetworkAdapterSource();
        if (identifier is null)
        {
            _identifier = new HttpDeviceIdentifier(timeout: _options.HttpTimeout);
            _ownsIdentifier = true;
        }
        else
        {
            _identifier = identifier;
        }
    }

    public event EventHandler<UsbProbeState>? StateChanged;

    public UsbProbeState State
    {
        get { lock (_gate) return _state; }
    }

    public UsbProbeOptions Options => _options;

    public static bool IsDriverLikelyMissing() =>
        OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null && !_loop.IsCompleted) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            _loop = Task.Run(() => LoopAsync(token));
        }
    }

    /// <summary>Probe now instead of waiting for the next poll.</summary>
    public void Trigger() => _wake.Release();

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
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        cts.Cancel();
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        cts.Dispose();
    }

    public async Task<UsbProbeState> ProbeOnceAsync(CancellationToken cancellationToken = default)
    {
        if (_options.RequireAdapter && !_adapters.HasAdapterInSubnet(_options.AdapterNetwork, _options.AdapterPrefixLength))
        {
            return new UsbProbeState(UsbProbeStatus.NoAdapter)
            {
                DriverMayBeMissing = IsDriverLikelyMissing(),
                Detail = $"No network adapter in {_options.AdapterNetwork}/{_options.AdapterPrefixLength}.",
            };
        }

        if (!await TcpReachableAsync(cancellationToken).ConfigureAwait(false))
        {
            return new UsbProbeState(UsbProbeStatus.AdapterButNoDevice)
            {
                Detail = $"No answer on {_options.DeviceAddress}:{_options.Port}.",
            };
        }

        try
        {
            var id = await _identifier.IdentifyAsync(_options.BaseUri, null, cancellationToken).ConfigureAwait(false);
            var endpoint = new DeviceEndpoint(_options.BaseUri, TransportKind.Usb).WithIdentity(id);
            return new UsbProbeState(UsbProbeStatus.Connected) { Device = id, Endpoint = endpoint };
        }
        catch (DeviceIdentificationException ex)
        {
            return new UsbProbeState(UsbProbeStatus.AdapterButNoDevice) { Detail = ex.Message };
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_ownsIdentifier && _identifier is IDisposable d) d.Dispose();
        _wake.Dispose();
    }

    private async Task<bool> TcpReachableAsync(CancellationToken ct)
    {
        using var socket = new Socket(_options.DeviceAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_options.ConnectTimeout);
        try
        {
            await socket.ConnectAsync(_options.DeviceAddress, _options.Port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UsbProbeState next;
            try
            {
                next = await ProbeOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                next = new UsbProbeState(UsbProbeStatus.AdapterButNoDevice) { Detail = ex.Message };
            }
            Publish(next);

            try
            {
                await _wake.WaitAsync(_options.PollInterval, ct).ConfigureAwait(false);
                while (_wake.CurrentCount > 0) _wake.Wait(0, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Publish(UsbProbeState next)
    {
        lock (_gate)
        {
            if (SameOutcome(_state, next)) return;
            _state = next;
        }
        var handler = StateChanged;
        if (handler is null) return;
        if (_options.EventContext is { } ctx) ctx.Post(_ => SafeInvoke(handler, next), null);
        else SafeInvoke(handler, next);
    }

    private void SafeInvoke(EventHandler<UsbProbeState> handler, UsbProbeState state)
    {
        foreach (var d in handler.GetInvocationList())
        {
            try { ((EventHandler<UsbProbeState>)d)(this, state); }
            catch { }
        }
    }

    private static bool SameOutcome(UsbProbeState a, UsbProbeState b) =>
        a.Status == b.Status
        && a.DriverMayBeMissing == b.DriverMayBeMissing
        && a.Device == b.Device;

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        try { _wake.Release(); }
        catch (ObjectDisposedException) { }
    }
}
