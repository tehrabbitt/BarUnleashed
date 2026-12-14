// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.Versioning;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace BarUnleashed.Ble.Windows;

/// <summary>
/// IGattLink over WinRT. Discovery is uncached, writes are with response, MaxPduSize comes from GattSession,
/// link loss is ConnectionStatusChanged to Disconnected after the link was seen connected.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRtGattLink : IGattLink
{
    private readonly ulong _address;
    private readonly string? _platformId;
    private readonly object _gate = new();
    private readonly object _dispatchGate = new();
    private readonly GattSubscriptionHub _hub;
    private readonly Dictionary<GattCharacteristicId, GattCharacteristic> _chars = [];
    private readonly List<GattDeviceService> _services = [];
    private BluetoothLEDevice? _device;
    private GattSession? _session;
    private bool _open;
    private bool _sawConnected;

    public WinRtGattLink(ulong address)
    {
        _address = address;
        _hub = new GattSubscriptionHub(EnableAsync, DisableAsync);
    }

    /// <summary>Opens by Windows device id (from ListPairedBarsAsync). Survives resolvable private addresses of bonded bars.</summary>
    public WinRtGattLink(string platformId, ulong address)
        : this(address)
    {
        _platformId = platformId;
    }

    public string DeviceId => BleAddress.Format(_address);

    public bool IsConnected
    {
        get { lock (_gate) return _open; }
    }

    public int MaxPduSize
    {
        get
        {
            try { return _session?.MaxPduSize ?? BleConstants.MinAttMtu; }
            catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex)) { return BleConstants.MinAttMtu; }
        }
    }

    public event EventHandler<GattLinkLostEventArgs>? LinkLost;

    public event EventHandler<int>? MaxPduSizeChanged;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_open) return;
        }
        await CloseAsync(raise: false).ConfigureAwait(false);
        try
        {
            var device = _platformId is not null
                ? await BluetoothLEDevice.FromIdAsync(_platformId).AsTask(cancellationToken).ConfigureAwait(false)
                : await BluetoothLEDevice.FromBluetoothAddressAsync(_address).AsTask(cancellationToken).ConfigureAwait(false);
            if (device is null) throw new BleTransportException(BleErrorKind.Unreachable, "The bar was not found by Windows.");
            var session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId).AsTask(cancellationToken).ConfigureAwait(false);
            session.MaintainConnection = true;
            session.MaxPduSizeChanged += OnMaxPduSizeChanged;
            device.ConnectionStatusChanged += OnConnectionStatusChanged;
            lock (_gate)
            {
                _device = device;
                _session = session;
                _sawConnected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
                _open = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException)
        {
            throw WinRtInterop.Map(ex, "Connect");
        }
    }

    public async Task<IReadOnlySet<GattCharacteristicId>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var device = RequireDevice();
        var found = new HashSet<GattCharacteristicId>();
        var wanted = BleCharacteristics.All.GroupBy(c => c.Service);
        try
        {
            foreach (var group in wanted)
            {
                var sr = await device.GetGattServicesForUuidAsync(group.Key, BluetoothCacheMode.Uncached).AsTask(cancellationToken).ConfigureAwait(false);
                if (sr.Status == GattCommunicationStatus.Success && sr.Services.Count == 0) continue;
                WinRtInterop.ThrowIfFailed(sr.Status, sr.ProtocolError, $"Service discovery {group.Key}");
                var service = sr.Services[0];
                lock (_gate) _services.Add(service);
                var cr = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken).ConfigureAwait(false);
                WinRtInterop.ThrowIfFailed(cr.Status, cr.ProtocolError, $"Characteristic discovery {group.Key}");
                foreach (var ch in cr.Characteristics)
                {
                    var id = new GattCharacteristicId(group.Key, ch.Uuid);
                    if (!group.Contains(id)) continue;
                    lock (_gate)
                    {
                        if (_chars.TryGetValue(id, out var old)) old.ValueChanged -= OnValueChanged;
                        _chars[id] = ch;
                    }
                    ch.ValueChanged += OnValueChanged;
                    found.Add(id);
                }
            }
            MarkConnectedIfSo(device);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException)
        {
            throw WinRtInterop.Map(ex, "Discovery");
        }
        return found;
    }

    public async Task<byte[]> ReadAsync(GattCharacteristicId characteristic, CancellationToken cancellationToken)
    {
        var ch = RequireCharacteristic(characteristic);
        try
        {
            var r = await ch.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken).ConfigureAwait(false);
            WinRtInterop.ThrowIfFailed(r.Status, r.ProtocolError, "Read");
            return WinRtInterop.ToBytes(r.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException)
        {
            throw WinRtInterop.Map(ex, "Read");
        }
    }

    public async Task WriteAsync(GattCharacteristicId characteristic, ReadOnlyMemory<byte> value, CancellationToken cancellationToken)
    {
        var ch = RequireCharacteristic(characteristic);
        try
        {
            var r = await ch.WriteValueWithResultAsync(WinRtInterop.ToBuffer(value.Span), GattWriteOption.WriteWithResponse)
                .AsTask(cancellationToken).ConfigureAwait(false);
            WinRtInterop.ThrowIfFailed(r.Status, r.ProtocolError, "Write");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException)
        {
            throw WinRtInterop.Map(ex, "Write");
        }
    }

    public Task<IAsyncDisposable> SubscribeAsync(GattCharacteristicId characteristic, GattSubscriptionKind kind, Action<byte[]> onValue, CancellationToken cancellationToken)
    {
        RequireCharacteristic(characteristic);
        return _hub.AddAsync(characteristic, kind, onValue, cancellationToken);
    }

    public Task DisconnectAsync() => CloseAsync(raise: true);

    private async Task EnableAsync(GattCharacteristicId id, GattSubscriptionKind kind, CancellationToken ct)
    {
        var ch = RequireCharacteristic(id);
        var value = kind == GattSubscriptionKind.Indicate
            ? GattClientCharacteristicConfigurationDescriptorValue.Indicate
            : GattClientCharacteristicConfigurationDescriptorValue.Notify;
        try
        {
            var r = await ch.WriteClientCharacteristicConfigurationDescriptorWithResultAsync(value).AsTask(ct).ConfigureAwait(false);
            WinRtInterop.ThrowIfFailed(r.Status, r.ProtocolError, "Subscribe");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException)
        {
            throw WinRtInterop.Map(ex, "Subscribe");
        }
    }

    private async Task DisableAsync(GattCharacteristicId id)
    {
        GattCharacteristic? ch;
        lock (_gate) _chars.TryGetValue(id, out ch);
        if (ch is null || !IsConnected) return;
        try
        {
            await ch.WriteClientCharacteristicConfigurationDescriptorWithResultAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex))
        {
        }
    }

    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        var id = new GattCharacteristicId(sender.Service.Uuid, sender.Uuid);
        var bytes = WinRtInterop.ToBytes(args.CharacteristicValue);
        lock (_dispatchGate) _hub.Dispatch(id, bytes);
    }

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        BluetoothConnectionStatus status;
        try { status = sender.ConnectionStatus; }
        catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex)) { status = BluetoothConnectionStatus.Disconnected; }
        if (status == BluetoothConnectionStatus.Connected)
        {
            lock (_gate) _sawConnected = true;
            return;
        }
        bool lost;
        lock (_gate) lost = _open && _sawConnected;
        if (lost) _ = CloseAsync(raise: true, reason: "Windows reported the bar as disconnected.");
    }

    private void OnMaxPduSizeChanged(GattSession sender, object args)
    {
        int size;
        try { size = sender.MaxPduSize; }
        catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex)) { return; }
        try { MaxPduSizeChanged?.Invoke(this, size); } catch { }
    }

    private void MarkConnectedIfSo(BluetoothLEDevice device)
    {
        try
        {
            if (device.ConnectionStatus == BluetoothConnectionStatus.Connected)
                lock (_gate) _sawConnected = true;
        }
        catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex))
        {
        }
    }

    private BluetoothLEDevice RequireDevice()
    {
        lock (_gate)
        {
            if (!_open || _device is null) throw new BleTransportException(BleErrorKind.NotConnected);
            return _device;
        }
    }

    private GattCharacteristic RequireCharacteristic(GattCharacteristicId id)
    {
        lock (_gate)
        {
            if (!_open) throw new BleTransportException(BleErrorKind.NotConnected);
            return _chars.TryGetValue(id, out var ch)
                ? ch
                : throw new BleTransportException(BleErrorKind.ServiceMissing, $"Characteristic {id} was not discovered.");
        }
    }

    private Task CloseAsync(bool raise, string reason = "Disconnected by the app.")
    {
        BluetoothLEDevice? device;
        GattSession? session;
        GattDeviceService[] services;
        GattCharacteristic[] chars;
        bool wasOpen;
        lock (_gate)
        {
            wasOpen = _open;
            _open = false;
            _sawConnected = false;
            device = _device;
            session = _session;
            services = _services.ToArray();
            chars = _chars.Values.ToArray();
            _device = null;
            _session = null;
            _services.Clear();
            _chars.Clear();
        }
        _hub.Clear();
        foreach (var c in chars)
        {
            try { c.ValueChanged -= OnValueChanged; } catch { }
        }
        foreach (var s in services)
        {
            try { s.Dispose(); } catch { }
        }
        if (session is not null)
        {
            try
            {
                session.MaxPduSizeChanged -= OnMaxPduSizeChanged;
                session.MaintainConnection = false;
                session.Dispose();
            }
            catch { }
        }
        if (device is not null)
        {
            try
            {
                device.ConnectionStatusChanged -= OnConnectionStatusChanged;
                device.Dispose();
            }
            catch { }
        }
        if (raise && wasOpen)
        {
            try { LinkLost?.Invoke(this, new GattLinkLostEventArgs(reason)); } catch { }
        }
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await CloseAsync(raise: true, reason: "Disposed.").ConfigureAwait(false);
}
