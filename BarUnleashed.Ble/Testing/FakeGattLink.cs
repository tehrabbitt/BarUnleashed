// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using BarUnleashed.Ble.Stream;
using BarUnleashed.Link.Stream;

namespace BarUnleashed.Ble.Testing;

public sealed class FakeGattLinkOptions
{
    /// <summary>HTTP server the fake bar forwards tunnelled bytes to, for example the simulator URL. Also the source of the forwarded state stream.</summary>
    public Uri? HttpTarget { get; init; }

    /// <summary>Overrides how the device side opens its loopback connection. Default: raw TCP to HttpTarget.</summary>
    public Func<CancellationToken, Task<System.IO.Stream>>? HttpConnector { get; init; }

    public int MaxPduSize { get; init; } = BleConstants.MaxAttMtu;
    public string DeviceId { get; init; } = "02:00:00:00:00:03";
    public string? SerialNumber { get; init; } = "SIM0000000000001";
    public string? Name { get; init; } = "BUSY Bar";
    public string? HardwareRevision { get; init; } = "22";
    public string? SoftwareRevision { get; init; } = "1.1.1";
    public byte BatteryLevel { get; init; } = 85;

    /// <summary>Forward the binary messages of HttpTarget's /api/status/ws to FFE1, as the firmware does with its state publisher.</summary>
    public bool ForwardStateStream { get; init; } = true;

    /// <summary>Additional or alternative source of serialized State messages.</summary>
    public Func<CancellationToken, IAsyncEnumerable<byte[]>>? StateSource { get; init; }

    /// <summary>Cut notifications to MTU - 3 bytes like a real stack would. The firmware always sends 237 byte records.</summary>
    public bool TruncateNotificationsToMtu { get; init; } = true;

    public bool IncludeTunnelService { get; init; } = true;
    public bool IncludeStreamService { get; init; } = true;

    public TimeSpan ConnectDelay { get; init; } = TimeSpan.Zero;

    /// <summary>Delay per indication or notification, to emulate radio latency.</summary>
    public TimeSpan ValueDelay { get; init; } = TimeSpan.Zero;

    /// <summary>Thrown by ConnectAsync when set, to emulate pairing or reachability failures.</summary>
    public Func<Exception?>? ConnectFailure { get; init; }
}

/// <summary>
/// Loopback IGattLink that plays the bar: tunnelled request bytes go to a real HTTP server over one held TCP connection
/// (like the firmware's connection to its own web server), responses come back as indications of at most
/// min(237, MTU - 3) bytes, the Session counter follows the firmware rules, and State messages are chunked onto FFE1.
/// For tests and for the app's simulator mode; no radio involved.
/// </summary>
public sealed class FakeGattLink : IGattLink
{
    private readonly FakeGattLinkOptions _options;
    private readonly GattSubscriptionHub _hub;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _indicateLock = new(1, 1);
    private readonly SemaphoreSlim _notifyLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<int> _writeSizes = [];
    private CancellationTokenSource? _session;
    private Task? _repeater;
    private TaskCompletionSource<System.IO.Stream> _tcpReady = NewTcs<System.IO.Stream>();
    private System.IO.Stream? _tcp;
    private bool _connected;
    private int _mtu;
    private uint _sessionValue;
    private uint _current;
    private uint _previous;
    private int _tcpOpened;
    private int _clientResets;
    private long _requestBytes;
    private bool _disposed;

    public FakeGattLink(FakeGattLinkOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.MaxPduSize is < BleConstants.MinAttMtu or > 517) throw new ArgumentOutOfRangeException(nameof(options));
        _mtu = options.MaxPduSize;
        _hub = new GattSubscriptionHub((_, _, _) => Task.CompletedTask, _ => Task.CompletedTask);
    }

    public string DeviceId => _options.DeviceId;

    public bool IsConnected
    {
        get { lock (_gate) return _connected; }
    }

    public int MaxPduSize => Volatile.Read(ref _mtu);

    public event EventHandler<GattLinkLostEventArgs>? LinkLost;

    public event EventHandler<int>? MaxPduSizeChanged;

    public uint SessionCounter
    {
        get { lock (_gate) return _sessionValue; }
    }

    public int TcpConnectionsOpened => Volatile.Read(ref _tcpOpened);

    public int ClientResets => Volatile.Read(ref _clientResets);

    public long RequestBytesReceived => Interlocked.Read(ref _requestBytes);

    public IReadOnlyList<int> WriteSizes
    {
        get { lock (_writeSizes) return _writeSizes.ToArray(); }
    }

    /// <summary>Return false to drop an outgoing tunnel indication (emulates a lost response).</summary>
    public Func<byte[], bool>? IndicationFilter { get; set; }

    public Task ConnectAsync(CancellationToken cancellationToken) => ConnectCoreAsync(cancellationToken);

    private async Task ConnectCoreAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_options.ConnectDelay > TimeSpan.Zero) await Task.Delay(_options.ConnectDelay, ct).ConfigureAwait(false);
        if (_options.ConnectFailure?.Invoke() is { } failure) throw failure;
        CancellationTokenSource session;
        lock (_gate)
        {
            if (_connected) return;
            _connected = true;
            _session = session = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            if (_options.IncludeTunnelService && _repeater is null && (_options.HttpConnector is not null || _options.HttpTarget is not null))
                _repeater = Task.Run(() => RepeaterLoopAsync(_lifetime.Token));
        }
        if (_options.IncludeStreamService)
        {
            if (_options.ForwardStateStream && _options.HttpTarget is not null) _ = Task.Run(() => ForwardStreamAsync(session.Token));
            if (_options.StateSource is not null) _ = Task.Run(() => PumpSourceAsync(_options.StateSource, session.Token));
        }
    }

    public Task<IReadOnlySet<GattCharacteristicId>> DiscoverAsync(CancellationToken cancellationToken)
    {
        EnsureConnected();
        var set = new HashSet<GattCharacteristicId>
        {
            BleCharacteristics.DeviceName, BleCharacteristics.SerialNumber, BleCharacteristics.HardwareRevision,
            BleCharacteristics.SoftwareRevision, BleCharacteristics.BatteryLevel, BleCharacteristics.BatteryStatus,
        };
        if (_options.IncludeTunnelService)
        {
            set.Add(BleCharacteristics.TunnelRx);
            set.Add(BleCharacteristics.TunnelTx);
            set.Add(BleCharacteristics.TunnelSession);
        }
        if (_options.IncludeStreamService)
        {
            set.Add(BleCharacteristics.StreamTx);
            set.Add(BleCharacteristics.StreamRx);
        }
        return Task.FromResult<IReadOnlySet<GattCharacteristicId>>(set);
    }

    public Task<byte[]> ReadAsync(GattCharacteristicId characteristic, CancellationToken cancellationToken)
    {
        EnsureConnected();
        byte[] value;
        if (characteristic == BleCharacteristics.TunnelSession)
        {
            value = new byte[4];
            lock (_gate) BinaryPrimitives.WriteUInt32LittleEndian(value, _sessionValue);
        }
        else if (characteristic == BleCharacteristics.SerialNumber) value = Utf8(_options.SerialNumber);
        else if (characteristic == BleCharacteristics.HardwareRevision) value = Utf8(_options.HardwareRevision);
        else if (characteristic == BleCharacteristics.SoftwareRevision) value = Utf8(_options.SoftwareRevision);
        else if (characteristic == BleCharacteristics.DeviceName) value = Utf8(_options.Name);
        else if (characteristic == BleCharacteristics.BatteryLevel) value = [_options.BatteryLevel];
        else if (characteristic == BleCharacteristics.BatteryStatus) value = [0];
        else if (characteristic == BleCharacteristics.TunnelTx || characteristic == BleCharacteristics.StreamTx || characteristic == BleCharacteristics.StreamRx) value = [];
        else throw new BleTransportException(BleErrorKind.ProtocolError, $"Characteristic {characteristic} not found.");
        return Task.FromResult(value);
    }

    public async Task WriteAsync(GattCharacteristicId characteristic, ReadOnlyMemory<byte> value, CancellationToken cancellationToken)
    {
        EnsureConnected();
        if (value.Length > BleConstants.MaxValueSize(MaxPduSize))
            throw new BleTransportException(BleErrorKind.ProtocolError, $"Write of {value.Length} bytes exceeds the attribute size for MTU {MaxPduSize}.");
        if (characteristic == BleCharacteristics.TunnelSession)
        {
            if (value.Length != 4 || BinaryPrimitives.ReadUInt32LittleEndian(value.Span) != 0) return;
            Interlocked.Increment(ref _clientResets);
            SessionReset();
            return;
        }
        if (characteristic != BleCharacteristics.TunnelRx)
        {
            if (characteristic == BleCharacteristics.StreamRx) return;
            throw new BleTransportException(BleErrorKind.ProtocolError, $"Characteristic {characteristic} is not writable.");
        }
        lock (_writeSizes) _writeSizes.Add(value.Length);
        Interlocked.Add(ref _requestBytes, value.Length);
        Task<System.IO.Stream> ready;
        lock (_gate) ready = _tcpReady.Task;
        var tcp = await ready.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        try
        {
            await tcp.WriteAsync(value, cancellationToken).ConfigureAwait(false);
            await tcp.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    public Task<IAsyncDisposable> SubscribeAsync(GattCharacteristicId characteristic, GattSubscriptionKind kind, Action<byte[]> onValue, CancellationToken cancellationToken)
    {
        EnsureConnected();
        if (characteristic != BleCharacteristics.TunnelTx && characteristic != BleCharacteristics.StreamTx
            && characteristic != BleCharacteristics.BatteryLevel && characteristic != BleCharacteristics.BatteryStatus)
            throw new BleTransportException(BleErrorKind.ProtocolError, $"Characteristic {characteristic} does not notify.");
        return _hub.AddAsync(characteristic, kind, onValue, cancellationToken);
    }

    public Task DisconnectAsync()
    {
        DropLink("Disconnected by the app.");
        return Task.CompletedTask;
    }

    /// <summary>Emulates the bar going out of range.</summary>
    public void SimulateLinkLoss(string reason = "Simulated link loss.") => DropLink(reason);

    public void SetMaxPduSize(int mtu)
    {
        Volatile.Write(ref _mtu, Math.Clamp(mtu, BleConstants.MinAttMtu, 517));
        try { MaxPduSizeChanged?.Invoke(this, mtu); } catch { }
    }

    /// <summary>Emulates requests made by another client: the counter jumps ahead of the app's local count.</summary>
    public void SetSessionCounter(uint value)
    {
        lock (_gate)
        {
            _sessionValue = value;
            _current = value;
            _previous = value;
        }
    }

    /// <summary>Sends raw bytes on the tunnel TX characteristic, for example stray bytes from an old response.</summary>
    public async Task InjectIndicationAsync(byte[] bytes)
    {
        await _indicateLock.WaitAsync().ConfigureAwait(false);
        try { _hub.Dispatch(BleCharacteristics.TunnelTx, bytes); }
        finally { _indicateLock.Release(); }
    }

    /// <summary>Chunks one serialized State message into 237 byte records and notifies them on FFE1.</summary>
    public async Task PushStateMessageAsync(byte[] message, CancellationToken cancellationToken = default)
    {
        await _notifyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsConnected || !_hub.HasListeners(BleCharacteristics.StreamTx)) return;
            foreach (var rec in StateStreamChunker.Split(message))
            {
                await NotifyRecordUnlockedAsync(rec, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _notifyLock.Release();
        }
    }

    /// <summary>Notifies one raw record on FFE1 (tests for broken or reordered chunks).</summary>
    public async Task PushStateRecordAsync(byte[] record, CancellationToken cancellationToken = default)
    {
        await _notifyLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await NotifyRecordUnlockedAsync(record, cancellationToken).ConfigureAwait(false); }
        finally { _notifyLock.Release(); }
    }

    private async Task NotifyRecordUnlockedAsync(byte[] rec, CancellationToken ct)
    {
        if (_options.ValueDelay > TimeSpan.Zero) await Task.Delay(_options.ValueDelay, ct).ConfigureAwait(false);
        var max = MaxPduSize - BleConstants.AttHeaderSize;
        var value = _options.TruncateNotificationsToMtu && rec.Length > max ? rec[..max] : rec;
        _hub.Dispatch(BleCharacteristics.StreamTx, value);
    }

    private async Task RepeaterLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (!ct.IsCancellationRequested)
        {
            System.IO.Stream tcp;
            try
            {
                tcp = await OpenLoopbackAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                try { await Task.Delay(500, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                continue;
            }
            Interlocked.Increment(ref _tcpOpened);
            lock (_gate)
            {
                if (_previous == _current) _current++;
                _tcp = tcp;
                _tcpReady.TrySetResult(tcp);
            }
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var n = await tcp.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (n == 0) break;
                    var data = buffer.AsSpan(0, n).ToArray();
                    if (!await IndicateAsync(data, ct).ConfigureAwait(false))
                    {
                        SessionReset();
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
            {
            }
            lock (_gate)
            {
                if (ReferenceEquals(_tcp, tcp)) _tcp = null;
                if (_tcpReady.Task.IsCompleted) _tcpReady = NewTcs<System.IO.Stream>();
                _sessionValue = _current;
                _previous = _current;
            }
            try { await tcp.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    private async Task<bool> IndicateAsync(byte[] data, CancellationToken ct)
    {
        await _indicateLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var offset = 0; offset < data.Length;)
            {
                var size = Math.Min(BleConstants.MaxValueSize(MaxPduSize), data.Length - offset);
                var chunk = data.AsSpan(offset, size).ToArray();
                offset += size;
                if (!IsConnected || !_hub.HasListeners(BleCharacteristics.TunnelTx)) return false;
                if (_options.ValueDelay > TimeSpan.Zero) await Task.Delay(_options.ValueDelay, ct).ConfigureAwait(false);
                if (IndicationFilter is { } f && !f(chunk)) continue;
                _hub.Dispatch(BleCharacteristics.TunnelTx, chunk);
            }
            return true;
        }
        finally
        {
            _indicateLock.Release();
        }
    }

    private void SessionReset()
    {
        System.IO.Stream? tcp;
        lock (_gate)
        {
            _current = 0;
            _previous = 0;
            _sessionValue = 0;
            tcp = _tcp;
            _tcp = null;
            if (_tcpReady.Task.IsCompleted) _tcpReady = NewTcs<System.IO.Stream>();
        }
        try { tcp?.Dispose(); } catch { }
    }

    private async Task<System.IO.Stream> OpenLoopbackAsync(CancellationToken ct)
    {
        if (_options.HttpConnector is { } connector) return await connector(ct).ConfigureAwait(false);
        var target = _options.HttpTarget!;
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(target.Host, target.Port, ct).ConfigureAwait(false);
        }
        catch
        {
            client.Dispose();
            throw;
        }
        return client.GetStream();
    }

    private async Task ForwardStreamAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var ws = new WebSocketStateStreamTransport(_options.HttpTarget!, null);
            try
            {
                await ws.ConnectAsync(ct).ConfigureAwait(false);
                await ws.SendTextAsync("{\"enable\":true}", ct).ConfigureAwait(false);
                while (!ct.IsCancellationRequested)
                {
                    var msg = await ws.ReceiveAsync(ct).ConfigureAwait(false);
                    if (msg is null) break;
                    await PushStateMessageAsync(msg, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
            }
            finally
            {
                await ws.DisposeAsync().ConfigureAwait(false);
            }
            try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task PumpSourceAsync(Func<CancellationToken, IAsyncEnumerable<byte[]>> source, CancellationToken ct)
    {
        try
        {
            await foreach (var msg in source(ct).WithCancellation(ct).ConfigureAwait(false))
                await PushStateMessageAsync(msg, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
    }

    private void DropLink(string reason)
    {
        CancellationTokenSource? session;
        lock (_gate)
        {
            if (!_connected) return;
            _connected = false;
            session = _session;
            _session = null;
        }
        session?.Cancel();
        session?.Dispose();
        _hub.Clear();
        try { LinkLost?.Invoke(this, new GattLinkLostEventArgs(reason)); } catch { }
    }

    private void EnsureConnected()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsConnected) throw new BleTransportException(BleErrorKind.NotConnected);
    }

    private static byte[] Utf8(string? s) => s is null ? [] : Encoding.UTF8.GetBytes(s);

    private static TaskCompletionSource<T> NewTcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        DropLink("Disposed.");
        _disposed = true;
        _lifetime.Cancel();
        System.IO.Stream? tcp;
        lock (_gate) tcp = _tcp;
        try { tcp?.Dispose(); } catch { }
        if (_repeater is not null)
        {
            try { await _repeater.ConfigureAwait(false); } catch { }
        }
        _lifetime.Dispose();
    }
}
