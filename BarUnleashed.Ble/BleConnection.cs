// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Ble.Http;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.Ble;

public enum BleConnectionState
{
    Idle,
    Connecting,
    Connected,
    Reconnecting,
    Disconnected,
    Failed,
}

public sealed record BleDeviceInfo
{
    public required string DeviceId { get; init; }
    public string? Name { get; init; }
    public string? SerialNumber { get; init; }
    public string? HardwareRevision { get; init; }
    public string? SoftwareRevision { get; init; }
    public string? ApiVersion { get; init; }
    public string? UsbMac { get; init; }
    public string? Model { get; init; }
    public int MaxPduSize { get; init; }
    public bool HasStateStream { get; init; }

    /// <summary>The state stream sends 237 byte records; below ATT MTU 240 they may arrive cut short and be rejected.</summary>
    public bool StateStreamMayBeTruncated => MaxPduSize < BleConstants.MaxAttMtu;
}

public sealed class BleConnectionOptions
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public IReadOnlyList<TimeSpan> ReconnectDelays { get; init; } =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    public bool AutoReconnect { get; init; } = true;

    /// <summary>Identify through the tunnel (GET /api/version, /api/status/device, /api/name) on every connect.</summary>
    public bool Identify { get; init; } = true;

    public TimeSpan IdentifyTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Events are posted here when set (for example the UI context), else raised on a pool thread.</summary>
    public SynchronizationContext? EventContext { get; init; }

    public BleHttpTunnelOptions Tunnel { get; init; } = new();
}

public sealed class BleConnectionStateChangedEventArgs(BleConnectionState previous, BleConnectionState current, TimeSpan? retryIn, BleTransportException? error) : EventArgs
{
    public BleConnectionState Previous { get; } = previous;
    public BleConnectionState Current { get; } = current;
    public TimeSpan? RetryIn { get; } = retryIn;
    public BleTransportException? Error { get; } = error;
}

/// <summary>
/// Lifecycle of one bar over BLE: connect, discover (uncached), verify the tunnel characteristics, subscribe, identify,
/// and reconnect with back-off after the link drops. The HTTP tunnel object stays the same across reconnects,
/// so HttpClients built from CreateHttpHandler keep working.
/// </summary>
public sealed class BleConnection : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly BleConnectionOptions _options;
    private readonly SemaphoreSlim _openGate = new(1, 1);
    private BleConnectionState _state = BleConnectionState.Idle;
    private TaskCompletionSource _connected = NewTcs();
    private CancellationTokenSource _lifetime = new();
    private Task? _reconnectLoop;
    private BleDeviceInfo? _device;
    private bool _userDisconnected;
    private bool _disposed;

    public BleConnection(IGattLink link, BleConnectionOptions? options = null)
    {
        Link = link ?? throw new ArgumentNullException(nameof(link));
        _options = options ?? new BleConnectionOptions();
        if (_options.ReconnectDelays.Count == 0) throw new ArgumentException("At least one reconnect delay is required.", nameof(options));
        Tunnel = new BleHttpTunnel(link, _options.Tunnel);
        BaseAddress = BaseAddressFor(link.DeviceId);
        Link.LinkLost += OnLinkLost;
    }

    public IGattLink Link { get; }

    public BleHttpTunnel Tunnel { get; }

    /// <summary>Base address for HttpClient. The host is never resolved; it only fills the Host header.</summary>
    public Uri BaseAddress { get; }

    public BleConnectionState State
    {
        get { lock (_gate) return _state; }
    }

    public BleDeviceInfo? Device
    {
        get { lock (_gate) return _device; }
    }

    public BleTransportException? LastError { get; private set; }

    public event EventHandler<BleConnectionStateChangedEventArgs>? StateChanged;

    public event EventHandler<BleDeviceInfo>? DeviceIdentified;

    public static Uri BaseAddressFor(string deviceId)
    {
        var host = BleAddress.TryParse(deviceId, out var a) ? "ble-" + BleAddress.Compact(a) : "ble-bar";
        return new Uri($"http://{host}.invalid/");
    }

    public HttpMessageHandler CreateHttpHandler() => new BleHttpHandler(Tunnel);

    /// <summary>Connects once. Throws BleTransportException on failure. After success, link loss triggers automatic reconnects.</summary>
    public async Task<BleDeviceInfo> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            _userDisconnected = false;
            if (_lifetime.IsCancellationRequested)
            {
                _lifetime.Dispose();
                _lifetime = new CancellationTokenSource();
            }
        }
        SetState(BleConnectionState.Connecting, null, null);
        try
        {
            var info = await OpenAsync(cancellationToken).ConfigureAwait(false);
            return info;
        }
        catch (Exception ex)
        {
            var bte = ToBle(ex);
            LastError = bte;
            try { await Link.DisconnectAsync().ConfigureAwait(false); } catch { }
            SetState(BleConnectionState.Failed, null, bte);
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested) throw;
            throw bte;
        }
    }

    /// <summary>Completes when the connection is (again) usable. Used by the stream transport and by requests.</summary>
    public Task WaitUntilConnectedAsync(CancellationToken cancellationToken)
    {
        Task t;
        lock (_gate) t = _connected.Task;
        return t.WaitAsync(cancellationToken);
    }

    public async Task DisconnectAsync()
    {
        Task? loop;
        lock (_gate)
        {
            _userDisconnected = true;
            _lifetime.Cancel();
            loop = _reconnectLoop;
        }
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); } catch { }
        }
        await Tunnel.DetachAsync().ConfigureAwait(false);
        try { await Link.DisconnectAsync().ConfigureAwait(false); } catch { }
        SetState(BleConnectionState.Disconnected, null, null);
    }

    private async Task<BleDeviceInfo> OpenAsync(CancellationToken ct)
    {
        await _openGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.ConnectTimeout);
            try
            {
                await Link.ConnectAsync(cts.Token).ConfigureAwait(false);
                var chars = await Link.DiscoverAsync(cts.Token).ConfigureAwait(false);
                var missing = BleCharacteristics.RequiredForTunnel.Where(c => !chars.Contains(c)).ToList();
                if (missing.Count > 0)
                    throw new BleTransportException(BleErrorKind.ServiceMissing, "Missing characteristics: " + string.Join(", ", missing));
                await Tunnel.AttachAsync(cts.Token).ConfigureAwait(false);

                var info = new BleDeviceInfo
                {
                    DeviceId = Link.DeviceId,
                    MaxPduSize = Link.MaxPduSize,
                    HasStateStream = chars.Contains(BleCharacteristics.StreamTx),
                    SerialNumber = await ReadTextAsync(chars, BleCharacteristics.SerialNumber, cts.Token).ConfigureAwait(false),
                    HardwareRevision = await ReadTextAsync(chars, BleCharacteristics.HardwareRevision, cts.Token).ConfigureAwait(false),
                    SoftwareRevision = await ReadTextAsync(chars, BleCharacteristics.SoftwareRevision, cts.Token).ConfigureAwait(false),
                    Name = await ReadTextAsync(chars, BleCharacteristics.DeviceName, cts.Token).ConfigureAwait(false),
                };

                if (_options.Identify)
                {
                    using var identifier = new HttpDeviceIdentifier(new BleHttpHandler(Tunnel), _options.IdentifyTimeout);
                    DeviceIdentity id;
                    try
                    {
                        id = await identifier.IdentifyAsync(BaseAddress, null, cts.Token).ConfigureAwait(false);
                    }
                    catch (DeviceIdentificationException ex)
                    {
                        var kind = ex.InnerException switch
                        {
                            HttpRequestException { InnerException: BleTransportException inner } => inner.Kind,
                            TaskCanceledException => BleErrorKind.Timeout,
                            _ => BleErrorKind.ResponseInvalid,
                        };
                        throw new BleTransportException(kind,
                            "Identification over Bluetooth failed: " + ex.Message, ex);
                    }
                    var previous = Device;
                    if (previous?.SerialNumber is { } known && !string.Equals(known, id.SerialNumber, StringComparison.OrdinalIgnoreCase))
                        throw new BleTransportException(BleErrorKind.ResponseInvalid, "A different bar answered at this address.");
                    info = info with
                    {
                        SerialNumber = id.SerialNumber,
                        ApiVersion = id.ApiVersion,
                        UsbMac = id.UsbMac,
                        Model = id.Model,
                        Name = id.Name ?? info.Name,
                    };
                }

                lock (_gate) _device = info;
                SetState(BleConnectionState.Connected, null, null);
                Raise(DeviceIdentified, info);
                return info;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new BleTransportException(BleErrorKind.Timeout, "Connecting over Bluetooth timed out.");
            }
        }
        finally
        {
            _openGate.Release();
        }
    }

    private async Task<string?> ReadTextAsync(IReadOnlySet<GattCharacteristicId> chars, GattCharacteristicId id, CancellationToken ct)
    {
        if (!chars.Contains(id)) return null;
        try
        {
            var raw = await Link.ReadAsync(id, ct).ConfigureAwait(false);
            var text = System.Text.Encoding.UTF8.GetString(raw).TrimEnd('\0').Trim();
            return text.Length == 0 ? null : text;
        }
        catch (BleTransportException)
        {
            return null;
        }
    }

    private void OnLinkLost(object? sender, GattLinkLostEventArgs e)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed || _userDisconnected || _state != BleConnectionState.Connected) return;
            if (!_options.AutoReconnect)
            {
                token = default;
            }
            else
            {
                token = _lifetime.Token;
                if (_reconnectLoop is { IsCompleted: false }) return;
                _reconnectLoop = Task.Run(() => ReconnectLoopAsync(token), CancellationToken.None);
            }
        }
        var err = new BleTransportException(BleErrorKind.LinkLost, e.Reason, e.Exception);
        LastError = err;
        if (!_options.AutoReconnect) SetState(BleConnectionState.Disconnected, null, err);
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        var attempt = 0;
        var lastError = LastError;
        while (!ct.IsCancellationRequested)
        {
            var delays = _options.ReconnectDelays;
            var delay = delays[Math.Min(attempt, delays.Count - 1)];
            attempt++;
            SetState(BleConnectionState.Reconnecting, delay, lastError);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
                await OpenAsync(ct).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                lastError = ToBle(ex);
                LastError = lastError;
                try { await Link.DisconnectAsync().ConfigureAwait(false); } catch { }
                if (IsPermanent(lastError.Kind))
                {
                    SetState(BleConnectionState.Failed, null, lastError);
                    return;
                }
            }
        }
    }

    private static bool IsPermanent(BleErrorKind kind) => kind is BleErrorKind.AccessDenied or BleErrorKind.BondedToAnotherHost
        or BleErrorKind.NotPaired or BleErrorKind.ServiceMissing or BleErrorKind.NoAdapter or BleErrorKind.NotSupported;

    private static BleTransportException ToBle(Exception ex) => ex switch
    {
        BleTransportException b => b,
        OperationCanceledException => new BleTransportException(BleErrorKind.Timeout, ex.Message, ex),
        HttpRequestException { InnerException: BleTransportException b } => b,
        _ => new BleTransportException(BleErrorKind.Unknown, ex.Message, ex),
    };

    private void SetState(BleConnectionState next, TimeSpan? retryIn, BleTransportException? error)
    {
        BleConnectionState prev;
        lock (_gate)
        {
            prev = _state;
            if (prev == next && retryIn is null && error is null) return;
            _state = next;
            if (next == BleConnectionState.Connected) _connected.TrySetResult();
            else if (_connected.Task.IsCompleted) _connected = NewTcs();
        }
        Raise(StateChanged, new BleConnectionStateChangedEventArgs(prev, next, retryIn, error));
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null) return;
        var ctx = _options.EventContext;
        if (ctx is null)
        {
            try { handler(this, args); } catch { }
        }
        else
        {
            ctx.Post(_ => { try { handler(this, args); } catch { } }, null);
        }
    }

    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return;
        }
        await DisconnectAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _disposed = true;
            _connected.TrySetException(new ObjectDisposedException(nameof(BleConnection)));
        }
        Link.LinkLost -= OnLinkLost;
        await Tunnel.DisposeAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
