// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Modules.Bluetooth;
using BarUnleashed.App.Services;
using BarUnleashed.Ble;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Bluetooth;

public static class BluetoothPage
{
    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<BluetoothPageView, BluetoothPageViewModel>(PageIds.Bluetooth, Strings.PageBluetooth, "Icon.Bluetooth", 81, s => new BluetoothPageViewModel(s));
}

/// <summary>--demo states for screenshots (with --sim).</summary>
public static class BluetoothDemo
{
    public const string Connected = "ble-connected";
    public const string Error = "ble-error";
    public const string RadioOff = "ble-off";
    public const string NoAdapter = "ble-noadapter";
    public const string Unsupported = "ble-unsupported";
    public const string Truncated = "ble-truncated";
    public const string BarOff = "ble-bar-off";
}

public sealed partial class BarItem(BluetoothPageViewModel owner, ulong address) : ObservableObject
{
    public BluetoothPageViewModel Owner { get; } = owner;
    public ulong Address { get; } = address;
    public string AddressText => BleAddress.Format(Address);
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? Signal { get; set; }
    [ObservableProperty] public partial int SignalLevel { get; set; }
    [ObservableProperty] public partial bool IsPairingMode { get; set; }
    [ObservableProperty] public partial bool IsPaired { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool ShowAddress { get; set; }
    public DiscoveredBar? Discovered { get; set; }
    public PairedBar? PairedInfo { get; set; }

    public double Bar1 => SignalLevel >= 1 ? 1 : 0.25;
    public double Bar2 => SignalLevel >= 2 ? 1 : 0.25;
    public double Bar3 => SignalLevel >= 3 ? 1 : 0.25;
    public bool CanPair => !IsPaired && !IsBusy;
    public bool CanConnect => IsPaired && !IsBusy && !IsActive;

    partial void OnSignalLevelChanged(int value)
    {
        OnPropertyChanged(nameof(Bar1));
        OnPropertyChanged(nameof(Bar2));
        OnPropertyChanged(nameof(Bar3));
    }

    partial void OnIsPairedChanged(bool value) => Refresh();
    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnIsActiveChanged(bool value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanPair));
        OnPropertyChanged(nameof(CanConnect));
    }
}

public sealed partial class BluetoothPageViewModel : PageViewModel
{
    private readonly BleService? _ble;
    private bool _demoDone;
    private BarUnleashed.Link.Stream.BleInfo? _lastLiveBle;

    public BluetoothPageViewModel(AppServices services) : base(services)
    {
        _ble = services.TryGet<BleService>();
        if (_ble is not null)
        {
            _ble.PropertyChanged += OnBle;
            _ble.Discovered.CollectionChanged += OnLists;
            _ble.Paired.CollectionChanged += OnLists;
        }
        Session.PropertyChanged += OnSession;
        services.Settings.PropertyChanged += OnSettings;
        Update();
    }

    public ObservableCollection<BarItem> Nearby { get; } = [];
    public ObservableCollection<BarItem> PairedBars { get; } = [];

    [ObservableProperty] public partial string HeroTitle { get; private set; } = "";
    [ObservableProperty] public partial string HeroText { get; private set; } = "";
    [ObservableProperty] public partial bool HeroOk { get; private set; }
    [ObservableProperty] public partial bool IsReady { get; private set; }
    [ObservableProperty] public partial bool CanRetry { get; private set; }
    [ObservableProperty] public partial bool IsScanning { get; private set; }
    [ObservableProperty] public partial bool IsSimulated { get; private set; }

    [ObservableProperty] public partial BleState? BarBleState { get; private set; }
    [ObservableProperty] public partial bool ShowBarBleOff { get; private set; }
    [ObservableProperty] public partial bool ShowBarBleOn { get; private set; }
    [ObservableProperty] public partial bool ShowBarBleConnected { get; private set; }
    [ObservableProperty] public partial bool IsTurningOn { get; private set; }

    [ObservableProperty] public partial bool ShowConnection { get; private set; }
    [ObservableProperty] public partial string ConnectionTitle { get; private set; } = "";
    [ObservableProperty] public partial string? ConnectionText { get; private set; }
    [ObservableProperty] public partial string? ConnectionDetail { get; private set; }
    [ObservableProperty] public partial bool ConnectionBusy { get; private set; }
    [ObservableProperty] public partial bool ConnectionOk { get; private set; }
    [ObservableProperty] public partial bool CanCancel { get; private set; }
    [ObservableProperty] public partial bool CanDisconnect { get; private set; }
    [ObservableProperty] public partial bool ShowUsbPreferred { get; private set; }
    [ObservableProperty] public partial bool ShowTruncated { get; private set; }
    [ObservableProperty] public partial string? TruncatedText { get; private set; }

    [ObservableProperty] public partial bool HasError { get; private set; }
    [ObservableProperty] public partial string? ErrorText { get; private set; }
    [ObservableProperty] public partial string? ErrorHint { get; private set; }

    public bool ShowGuidance => IsReady && !ConnectionOk;
    public bool HasNearby => Nearby.Count > 0;
    public bool HasPaired => PairedBars.Count > 0;
    public bool ShowNothingFound => IsReady && Nearby.Count == 0;
    public bool IsAdvanced => Services.Settings.AdvancedMode;

    public override bool IsReadyForScreenshot => IsLoaded && (_demoDone || Services.Options.Demo is null);

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        if (_ble is null) { Update(); return; }
        await ApplyDemoBeforeAsync();
        await _ble.RefreshAsync(ct);
        _ble.StartScan();
        await RefreshBarBleAsync(ct);
        Update();
        await ApplyDemoAfterAsync(ct);
        UpdateBarBle();
        _demoDone = true;
        OnPropertyChanged(nameof(IsReadyForScreenshot));
    }

    protected override void OnNavigatedFrom()
    {
        if (_ble is not null) _ = _ble.StopScanAsync();
    }

    private async Task ApplyDemoBeforeAsync()
    {
        if (_ble is null || !Services.Options.Simulator) return;
        switch (Services.Options.Demo)
        {
            case BluetoothDemo.RadioOff: _ble.ForcedAdapterState = BleAdapterState.RadioOff; break;
            case BluetoothDemo.NoAdapter: _ble.ForcedAdapterState = BleAdapterState.NoAdapter; break;
            case BluetoothDemo.Unsupported: _ble.ForceUnsupported(); break;
            case BluetoothDemo.BarOff:
                if (Program.Simulator is { } sim) lock (sim.State.Sync) sim.State.BleStatus = "disabled";
                break;
        }
        for (var i = 0; i < 100 && !Session.IsConnected; i++) await Task.Delay(50);
    }

    private async Task ApplyDemoAfterAsync(CancellationToken ct)
    {
        if (_ble is null || !Services.Options.Simulator) return;
        switch (Services.Options.Demo)
        {
            case BluetoothDemo.Connected or BluetoothDemo.Truncated:
                for (var i = 0; i < 60 && _ble.Discovered.Count == 0; i++) await Task.Delay(50, ct);
                if (_ble.Discovered.FirstOrDefault() is { } bar) await _ble.PairAndConnectAsync(bar);
                for (var i = 0; i < 100 && Session.Devices.All(d => d.Endpoints.Count < 2); i++) await Task.Delay(50, ct);
                break;
            case BluetoothDemo.Error:
                for (var i = 0; i < 60 && _ble.Discovered.Count == 0; i++) await Task.Delay(50, ct);
                _ble.ShowError(BleErrorKind.BondedToAnotherHost);
                break;
            default:
                for (var i = 0; i < 60 && _ble.Discovered.Count == 0 && _ble.IsReady; i++) await Task.Delay(50, ct);
                break;
        }
        Update();
    }

    private async Task RefreshBarBleAsync(CancellationToken ct)
    {
        if (!Session.IsConnected || Session.IsBle) { BarBleState = null; return; }
        var status = await Session.RunAsync((c, t) => c.Ble.GetStatusAsync(t), toastErrors: false, ct: ct);
        BarBleState = status?.Status;
    }

    private void OnBle(object? sender, PropertyChangedEventArgs e) => Update();

    private void OnLists(object? sender, NotifyCollectionChangedEventArgs e) => Update();

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsService.AdvancedMode)) return;
        OnPropertyChanged(nameof(IsAdvanced));
        Update();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.Status) or nameof(DeviceSession.Endpoint) or nameof(DeviceSession.Devices))
        {
            if (e.PropertyName == nameof(DeviceSession.Status) && Session.IsConnected && IsLoaded) _ = RefreshBarBleAsync(PageToken);
            Update();
        }
        else if (e.PropertyName == nameof(DeviceSession.Live) && !Session.IsBle && IsLoaded && Session.Live.Ble != _lastLiveBle)
        {
            var first = _lastLiveBle is null;
            _lastLiveBle = Session.Live.Ble;
            if (!first) _ = RefreshBarBleAsync(PageToken);
        }
    }

    partial void OnBarBleStateChanged(BleState? value) => UpdateBarBle();

    private void UpdateBarBle()
    {
        var usb = Session.IsConnected && !Session.IsBle;
        ShowBarBleOff = usb && BarBleState is BleState.Disabled or BleState.Reset;
        ShowBarBleOn = usb && BarBleState is BleState.Enabled or BleState.Connectable;
        ShowBarBleConnected = usb && BarBleState is BleState.Connected && _ble?.IsConnected != true;
    }

    [RelayCommand]
    private async Task TurnOnBarBle()
    {
        IsTurningOn = true;
        try
        {
            var ok = await Session.RunAsync((c, ct) => c.Ble.EnableAsync(ct), ct: PageToken);
            if (ok)
            {
                Dialogs.ShowToast(BluetoothStrings.TurnedOn, ToastKind.Success);
                await Task.Delay(800, PageToken);
                await RefreshBarBleAsync(PageToken);
            }
        }
        catch (OperationCanceledException) { }
        finally { IsTurningOn = false; }
    }

    [RelayCommand]
    private async Task Retry()
    {
        if (_ble is null) return;
        await _ble.RefreshAsync(PageToken);
        _ble.StartScan();
        Update();
    }

    [RelayCommand]
    private async Task Rescan()
    {
        if (_ble is null) return;
        await _ble.StopScanAsync();
        _ble.StartScan();
    }

    [RelayCommand]
    private async Task Pair(BarItem item)
    {
        if (_ble is null) return;
        if (item.Discovered is { } d) await _ble.PairAndConnectAsync(d);
    }

    [RelayCommand]
    private async Task Connect(BarItem item)
    {
        if (_ble is null) return;
        var paired = item.PairedInfo ?? _ble.Paired.FirstOrDefault(p => p.Address == item.Address);
        await _ble.ConnectAsync(item.Address, item.Name, paired);
    }

    [RelayCommand]
    private async Task Forget(BarItem item)
    {
        if (_ble is null) return;
        var paired = item.PairedInfo ?? _ble.Paired.FirstOrDefault(p => p.Address == item.Address);
        if (paired is null) return;
        if (!await Dialogs.ConfirmAsync(BluetoothStrings.ForgetTitle, BluetoothStrings.ForgetText, BluetoothStrings.Forget, destructive: true)) return;
        await _ble.ForgetAsync(paired);
    }

    [RelayCommand]
    private async Task Disconnect()
    {
        if (_ble is not null) await _ble.DisconnectAsync();
    }

    [RelayCommand]
    private void CancelConnect() => _ble?.CancelConnect();

    [RelayCommand]
    private void DismissError() => _ble?.ClearError();

    private void Update()
    {
        var ble = _ble;
        IsSimulated = ble?.Kind == BlePlatformKind.Simulated;
        var state = ble is null || !ble.IsAvailable ? BleAdapterState.NotSupportedOs : ble.AdapterState;
        (HeroTitle, HeroText) = state switch
        {
            BleAdapterState.Ready => (BluetoothStrings.StateReadyTitle, ble!.IsScanning ? BluetoothStrings.StateReadyText : BluetoothStrings.StateReadyIdleText),
            BleAdapterState.RadioOff => (BluetoothStrings.StateOffTitle, BluetoothStrings.StateOffText),
            BleAdapterState.NoAdapter => (BluetoothStrings.StateNoAdapterTitle, BluetoothStrings.StateNoAdapterText),
            BleAdapterState.NoLowEnergy => (BluetoothStrings.StateNoLeTitle, BluetoothStrings.StateNoLeText),
            BleAdapterState.AccessDenied => (BluetoothStrings.StateDeniedTitle, BluetoothStrings.StateDeniedText),
            BleAdapterState.NotSupportedOs => (BluetoothStrings.StateUnsupportedTitle, UnsupportedText()),
            _ => (BluetoothStrings.StateUnknownTitle, BluetoothStrings.StateUnknownText),
        };
        HeroOk = state == BleAdapterState.Ready;
        IsReady = HeroOk;
        CanRetry = ble is { IsAvailable: true } && !HeroOk;
        IsScanning = ble?.IsScanning == true;

        UpdateItems();
        UpdateConnection();
        UpdateError();
        UpdateBarBle();
        OnPropertyChanged(nameof(HasNearby));
        OnPropertyChanged(nameof(HasPaired));
        OnPropertyChanged(nameof(ShowNothingFound));
        OnPropertyChanged(nameof(ShowGuidance));
    }

    private static string UnsupportedText()
    {
#if WINDOWS_BLE
        return BluetoothStrings.StateUnsupportedWindows;
#else
        return BluetoothStrings.StateUnsupportedBuild;
#endif
    }

    private void UpdateItems()
    {
        var ble = _ble;
        var discovered = ble?.Discovered.ToList() ?? [];
        var paired = ble?.Paired.ToList() ?? [];
        var pairedSet = paired.Select(p => p.Address).ToHashSet();

        SyncItems(Nearby, discovered.Select(d => d.Address).ToList(), (item, i) =>
        {
            var d = discovered[i];
            item.Discovered = d;
            item.Name = string.IsNullOrWhiteSpace(d.Name) ? BluetoothStrings.UnnamedBar : d.Name!;
            item.SignalLevel = d.Rssi >= -60 ? 3 : d.Rssi >= -75 ? 2 : 1;
            item.Signal = item.SignalLevel switch { 3 => BluetoothStrings.SignalStrong, 2 => BluetoothStrings.SignalGood, _ => BluetoothStrings.SignalWeak };
            item.IsPairingMode = d.IsPairingMode;
            item.IsPaired = pairedSet.Contains(d.Address);
            ApplyCommon(item);
        });
        SyncItems(PairedBars, paired.Select(p => p.Address).ToList(), (item, i) =>
        {
            var p = paired[i];
            item.PairedInfo = p;
            item.Name = string.IsNullOrWhiteSpace(p.Name) ? BluetoothStrings.UnnamedBar : p.Name!;
            item.IsPaired = true;
            ApplyCommon(item);
        });
    }

    private void ApplyCommon(BarItem item)
    {
        item.IsBusy = _ble?.BusyAddress == item.Address;
        item.IsActive = _ble?.ActiveAddress == item.Address && _ble.ConnectionState is BleConnectionState.Connected or BleConnectionState.Reconnecting;
        item.ShowAddress = IsAdvanced;
    }

    private void SyncItems(ObservableCollection<BarItem> target, List<ulong> addresses, Action<BarItem, int> fill)
    {
        if (!target.Select(t => t.Address).SequenceEqual(addresses))
        {
            var old = target.ToDictionary(t => t.Address);
            target.Clear();
            foreach (var a in addresses) target.Add(old.TryGetValue(a, out var existing) ? existing : new BarItem(this, a));
        }
        for (var i = 0; i < target.Count; i++) fill(target[i], i);
    }

    private void UpdateConnection()
    {
        var ble = _ble;
        if (ble is null) { ShowConnection = false; return; }
        var name = ble.ActiveName ?? BluetoothStrings.UnnamedBar;
        var state = ble.ConnectionState;
        var busy = ble.BusyStep;
        ShowConnection = busy is not null || state is BleConnectionState.Connecting or BleConnectionState.Connected or BleConnectionState.Reconnecting;
        ConnectionBusy = busy is not null || state is BleConnectionState.Connecting or BleConnectionState.Reconnecting;
        ConnectionOk = state == BleConnectionState.Connected && busy is null;
        CanCancel = busy is not null;
        CanDisconnect = state is BleConnectionState.Connected or BleConnectionState.Reconnecting && busy is null;
        ConnectionTitle = busy switch
        {
            BleStep.Pairing => Format(BluetoothStrings.StepPairing, name),
            BleStep.Connecting => Format(BluetoothStrings.StepConnecting, name),
            _ => state switch
            {
                BleConnectionState.Connected => Format(BluetoothStrings.StateConnected, name),
                BleConnectionState.Reconnecting when ble.RetryIn is { } r => Format(BluetoothStrings.StateReconnectingIn, Math.Max(1, (int)Math.Round(r.TotalSeconds))),
                BleConnectionState.Reconnecting => Format(BluetoothStrings.StateReconnecting, name),
                BleConnectionState.Failed => Format(BluetoothStrings.StateFailed, name),
                _ => Format(BluetoothStrings.StepConnecting, name),
            },
        };
        ConnectionText = ConnectionOk ? BluetoothStrings.ConnectedText : null;
        var d = ble.Device;
        ConnectionDetail = ConnectionOk && d is not null && IsAdvanced
            ? Format(BluetoothStrings.ConnectedDetail, d.SerialNumber ?? "?", d.ApiVersion ?? "?", d.MaxPduSize)
            : null;
        ShowTruncated = ConnectionOk && d is { StateStreamMayBeTruncated: true };
        TruncatedText = d is null ? null : Format(BluetoothStrings.TruncatedText, d.MaxPduSize);
        ShowUsbPreferred = ConnectionOk && Session.IsConnected && !Session.IsBle
            && d?.SerialNumber is { } serial && string.Equals(Session.CurrentDevice?.SerialNumber, serial, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateError()
    {
        var kind = _ble?.LastError;
        HasError = kind is not null;
        ErrorText = kind is { } k ? BleErrorText.For(k) : null;
        ErrorHint = kind switch
        {
            BleErrorKind.BondedToAnotherHost => BluetoothStrings.HintBonded,
            BleErrorKind.PairingRejected or BleErrorKind.PairingCanceled => BluetoothStrings.HintRejected,
            BleErrorKind.Unreachable or BleErrorKind.Timeout or BleErrorKind.LinkLost => BluetoothStrings.HintUnreachable,
            BleErrorKind.NotPaired => BluetoothStrings.HintNotPaired,
            _ => null,
        };
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    public override void Dispose()
    {
        if (_ble is not null)
        {
            _ble.PropertyChanged -= OnBle;
            _ble.Discovered.CollectionChanged -= OnLists;
            _ble.Paired.CollectionChanged -= OnLists;
        }
        Session.PropertyChanged -= OnSession;
        Services.Settings.PropertyChanged -= OnSettings;
        base.Dispose();
    }
}
