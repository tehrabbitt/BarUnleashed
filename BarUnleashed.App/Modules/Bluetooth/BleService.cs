// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using BarUnleashed.App.Services;
using BarUnleashed.Ble;
using BarUnleashed.Ble.Testing;
using BarUnleashed.Link;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
#if WINDOWS_BLE
using BarUnleashed.Ble.Windows;
#endif

namespace BarUnleashed.App.Modules.Bluetooth;

public enum BlePlatformKind { Unsupported, Windows, Simulated }

/// <summary>Bluetooth state for the app: adapter, scan results, paired bars and the one active connection.</summary>
public sealed partial class BleService : ObservableObject, IAsyncDisposable
{
    public const string KeyLastAddress = "ble.last_address";

    private readonly AppServices _services;
    private readonly SynchronizationContext? _ui;
    private readonly BleDeviceTracker _tracker;
    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private IGattLink? _link;
    private BleConnection? _connection;
    private BleDeviceTransport? _transport;
    private CancellationTokenSource? _connectCts;

    public BleService(AppServices services, IBlePlatform? platform, BlePlatformKind kind)
    {
        _services = services;
        _ui = SynchronizationContext.Current;
        Platform = platform;
        Kind = platform is null ? BlePlatformKind.Unsupported : kind;
        _tracker = new BleDeviceTracker(_ui);
        _tracker.Changed += (_, bars) => Sync(Discovered, bars);
    }

    public static (IBlePlatform? Platform, BlePlatformKind Kind) PickPlatform(AppOptions options, Uri? simulatorUrl, int? simulatedPdu = null)
    {
        if (options.Simulator && simulatorUrl is not null)
            return (new SimulatedBlePlatform(simulatorUrl, maxPduSize: simulatedPdu ?? BleConstants.MaxAttMtu), BlePlatformKind.Simulated);
#if WINDOWS_BLE
        if (WindowsBle.IsSupported) return (WindowsBle.Platform, BlePlatformKind.Windows);
#endif
        return (null, BlePlatformKind.Unsupported);
    }

    public IBlePlatform? Platform { get; private set; }
    public BlePlatformKind Kind { get; private set; }
    public bool IsAvailable => Platform is not null;

    public ObservableCollection<DiscoveredBar> Discovered { get; } = [];
    public ObservableCollection<PairedBar> Paired { get; } = [];

    [ObservableProperty] public partial BleAdapterState AdapterState { get; private set; } = BleAdapterState.Unknown;
    [ObservableProperty] public partial bool IsScanning { get; private set; }
    [ObservableProperty] public partial BleConnectionState ConnectionState { get; private set; } = BleConnectionState.Idle;
    [ObservableProperty] public partial ulong? ActiveAddress { get; private set; }
    [ObservableProperty] public partial string? ActiveName { get; private set; }
    [ObservableProperty] public partial BleDeviceInfo? Device { get; private set; }
    [ObservableProperty] public partial TimeSpan? RetryIn { get; private set; }
    [ObservableProperty] public partial BleErrorKind? LastError { get; private set; }
    [ObservableProperty] public partial ulong? BusyAddress { get; private set; }
    [ObservableProperty] public partial string? BusyStep { get; private set; }

    public bool IsConnected => ConnectionState == BleConnectionState.Connected;
    public bool IsReady => Platform is not null && AdapterState == BleAdapterState.Ready;

    /// <summary>For screenshots and tests: pretend the adapter is in this state.</summary>
    internal BleAdapterState? ForcedAdapterState { get; set; }

    internal void ForceUnsupported()
    {
        Platform = null;
        Kind = BlePlatformKind.Unsupported;
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(IsReady));
    }

    internal void ShowError(BleErrorKind kind) => LastError = kind;

    public void ClearError() => LastError = null;

    /// <summary>Hands the live Bluetooth transport to the session for the endpoint this service published.</summary>
    public IDeviceTransport? CreateTransport(DeviceEndpoint ep)
    {
        var t = _transport;
        if (t is null || ep.Transport != TransportKind.Ble) return null;
        return DeviceEndpoint.EndpointKey(ep.BaseUri) == DeviceEndpoint.EndpointKey(t.BaseAddress) ? t : null;
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (Platform is null) { AdapterState = BleAdapterState.NotSupportedOs; return; }
        try { AdapterState = ForcedAdapterState ?? await Platform.GetAdapterStateAsync(ct); }
        catch (Exception ex) when (!ErrorText.IsCancellation(ex)) { AdapterState = BleAdapterState.Unknown; }
        OnPropertyChanged(nameof(IsReady));
        if (AdapterState != BleAdapterState.Ready) { Sync(Paired, []); return; }
        try { Sync(Paired, await Platform.ListPairedBarsAsync(ct)); }
        catch (Exception ex) when (!ErrorText.IsCancellation(ex)) { Sync(Paired, []); }
    }

    public void StartScan()
    {
        if (!IsReady || IsScanning || Platform is null) return;
        _tracker.Clear();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        var scanner = Platform.CreateScanner();
        IsScanning = true;
        _scanTask = Task.Run(async () =>
        {
            try { await _tracker.RunAsync(scanner, ct); }
            catch (BleTransportException ex) { Post(() => LastError = ex.Kind); }
            catch (Exception) { }
            finally
            {
                try { await scanner.DisposeAsync(); } catch (Exception) { }
                Post(() => IsScanning = false);
            }
        }, CancellationToken.None);
    }

    public async Task StopScanAsync()
    {
        var cts = _scanCts;
        _scanCts = null;
        if (cts is null) return;
        await cts.CancelAsync();
        if (_scanTask is { } t) { try { await t; } catch (Exception) { } }
        cts.Dispose();
        IsScanning = false;
    }

    public async Task<bool> PairAndConnectAsync(DiscoveredBar bar)
    {
        if (Platform is null) return false;
        LastError = null;
        BusyAddress = bar.Address;
        BusyStep = BleStep.Pairing;
        try
        {
            await Platform.PairAsync(bar.Address, bar.IsPairingMode);
        }
        catch (BleTransportException ex)
        {
            LastError = ex.Kind;
            BusyAddress = null;
            BusyStep = null;
            return false;
        }
        catch (Exception ex) when (!ErrorText.IsCancellation(ex))
        {
            LastError = BleErrorKind.Unknown;
            BusyAddress = null;
            BusyStep = null;
            return false;
        }
        await RefreshAsync();
        var paired = Paired.FirstOrDefault(p => p.Address == bar.Address);
        return await ConnectAsync(bar.Address, bar.Name, paired);
    }

    public async Task<bool> ConnectAsync(ulong address, string? name, PairedBar? paired = null)
    {
        if (Platform is null) return false;
        await DisconnectAsync();
        LastError = null;
        BusyAddress = address;
        BusyStep = BleStep.Connecting;
        ActiveAddress = address;
        ActiveName = name ?? paired?.Name;
        _connectCts = new CancellationTokenSource();
        var link = CreateLink(address, paired);
        var connection = new BleConnection(link, new BleConnectionOptions { EventContext = _ui });
        connection.StateChanged += OnConnectionState;
        connection.DeviceIdentified += OnIdentified;
        _link = link;
        _connection = connection;
        try
        {
            var info = await connection.ConnectAsync(_connectCts.Token);
            if (!ReferenceEquals(connection, _connection)) return false;
            Device = info;
            ActiveName = info.Name ?? ActiveName;
            _transport = new BleDeviceTransport(connection);
            _services.Session.Connections.AddOrUpdateEndpoint(_transport.Endpoint);
            _services.Settings.Set(KeyLastAddress, address.ToString(CultureInfo.InvariantCulture));
            return true;
        }
        catch (BleTransportException ex)
        {
            if (ReferenceEquals(connection, _connection)) { LastError = ex.Kind; await DropAsync(); }
            return false;
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(connection, _connection)) await DropAsync();
            return false;
        }
        finally
        {
            if (ActiveAddress == address) { BusyAddress = null; BusyStep = null; }
        }
    }

    private IGattLink CreateLink(ulong address, PairedBar? paired)
    {
#if WINDOWS_BLE
        if (Kind == BlePlatformKind.Windows && paired is not null && WindowsBle.IsSupported) return WindowsBle.CreateLink(paired);
#endif
        return Platform!.CreateLink(address);
    }

    public void CancelConnect() => _connectCts?.Cancel();

    public async Task DisconnectAsync()
    {
        _connectCts?.Cancel();
        await DropAsync();
        ConnectionState = BleConnectionState.Idle;
        OnPropertyChanged(nameof(IsConnected));
    }

    public async Task<bool> ForgetAsync(PairedBar bar)
    {
        if (Platform is null) return false;
        if (ActiveAddress == bar.Address) await DisconnectAsync();
        try
        {
            await Platform.UnpairAsync(bar.Address);
        }
        catch (BleTransportException ex)
        {
            LastError = ex.Kind;
            return false;
        }
        if (_services.Settings.Get(KeyLastAddress) == bar.Address.ToString(CultureInfo.InvariantCulture)) _services.Settings.Set(KeyLastAddress, null);
        await RefreshAsync();
        return true;
    }

    /// <summary>Reconnects to the bar used last time, if it is still paired.</summary>
    public async Task AutoConnectAsync()
    {
        if (Kind != BlePlatformKind.Windows) return;
        if (!ulong.TryParse(_services.Settings.Get(KeyLastAddress), NumberStyles.Integer, CultureInfo.InvariantCulture, out var address)) return;
        await RefreshAsync();
        if (Paired.FirstOrDefault(p => p.Address == address) is { } paired && _connection is null)
            await ConnectAsync(address, paired.Name, paired);
    }

    private void OnConnectionState(object? sender, BleConnectionStateChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _connection)) return;
        ConnectionState = e.Current;
        RetryIn = e.RetryIn;
        if (e.Error is { } err && e.Current is BleConnectionState.Failed or BleConnectionState.Reconnecting) LastError = err.Kind;
        if (e.Current == BleConnectionState.Connected) LastError = null;
        OnPropertyChanged(nameof(IsConnected));
        if (e.Current == BleConnectionState.Failed && _transport is not null) _ = DropAsync();
    }

    private void OnIdentified(object? sender, BleDeviceInfo info)
    {
        if (!ReferenceEquals(sender, _connection)) return;
        Device = info;
        if (_transport is not null) _services.Session.Connections.AddOrUpdateEndpoint(_transport.Endpoint);
    }

    private async Task DropAsync()
    {
        var transport = _transport;
        var connection = _connection;
        var link = _link;
        _transport = null;
        _connection = null;
        _link = null;
        if (transport is not null) _services.Session.Connections.RemoveEndpoint(transport.BaseAddress);
        if (connection is not null)
        {
            connection.StateChanged -= OnConnectionState;
            connection.DeviceIdentified -= OnIdentified;
            try { await connection.DisposeAsync(); } catch (Exception) { }
        }
        if (link is not null) { try { await link.DisposeAsync(); } catch (Exception) { } }
        Device = null;
        RetryIn = null;
        if (ConnectionState is not BleConnectionState.Failed) ConnectionState = BleConnectionState.Idle;
        OnPropertyChanged(nameof(IsConnected));
    }

    private void Post(Action a)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) a();
        else _ui.Post(_ => a(), null);
    }

    private static void Sync<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        var list = source.ToList();
        if (target.SequenceEqual(list)) return;
        target.Clear();
        foreach (var x in list) target.Add(x);
    }

    public async ValueTask DisposeAsync()
    {
        await StopScanAsync();
        await DropAsync();
    }
}

public static class BleStep
{
    public const string Pairing = "pairing";
    public const string Connecting = "connecting";
}
