// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkDevice = BarUnleashed.Link.Discovery.KnownDevice;

namespace BarUnleashed.App.Pages.Lan;

public static class LanPage
{
    static LanPage()
    {
        ViewRegistry.Register<LanConnectViewModel, LanConnectView>();
    }

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<LanPageView, LanPageViewModel>(PageIds.FindLan, LanStrings.PageTitle, "Icon.Network", 80, s => new LanPageViewModel(s))
        with { HomeTileText = LanStrings.HomeTile };
}

public sealed class LanTokenItem(AccessToken token, bool isThisPc, LanPageViewModel owner)
{
    public AccessToken Token { get; } = token;
    public LanPageViewModel Owner { get; } = owner;
    public bool IsThisPc { get; } = isThisPc;
    public string Name => string.IsNullOrWhiteSpace(Token.Name) ? Token.ShortId : Token.Name;
    public string DisplayId => Token.DisplayId ?? Token.ShortId;
    public string Detail
    {
        get
        {
            var created = string.Format(CultureInfo.CurrentCulture, LanStrings.TokenCreated, When(Token.CreatedAt));
            var used = Token.LastUsedAt is > 0 ? string.Format(CultureInfo.CurrentCulture, LanStrings.TokenLastUsed, When(Token.LastUsedAt)) : LanStrings.TokenNeverUsed;
            return $"{created}, {used}";
        }
    }

    private static string When(long? ms) => ms is > 0
        ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture)
        : "-";
}

public sealed class LanBarItem(LinkDevice device, DeviceEndpoint lan, string status, bool isCurrent, bool isThisBar, LanPageViewModel owner)
{
    public LinkDevice Device { get; } = device;
    public DeviceEndpoint Lan { get; } = lan;
    public LanPageViewModel Owner { get; } = owner;
    public string Name => Device.Name ?? Lan.Name ?? Lan.BaseUri.Host;
    public string Address => Lan.BaseUri.Authority;
    public string Status { get; } = status;
    public bool IsCurrent { get; } = isCurrent;
    public bool IsThisBar { get; } = isThisBar;
    public bool CanConnect => !IsCurrent && !IsThisBar;
}

public sealed partial class LanPageViewModel : PageViewModel
{
    private static readonly string[] ModeNames = [LanStrings.AccessOff, LanStrings.AccessOpen, LanStrings.AccessPassword];
    private readonly LanPairing _pairing;
    private bool _syncingMode;
    private int _loads;

    public LanPageViewModel(AppServices services) : base(services)
    {
        _pairing = LanModule.Pairing(services);
        Pair = new LanPairFlowViewModel(_pairing,
            () => CanManage,
            op => Session.RunAsync(op, toastErrors: false),
            () => Session.Capabilities?.AccessTokens ?? true,
            LanAddressFor,
            OnPairedAsync);
        Pair.PropertyChanged += OnPairChanged;
        Session.PropertyChanged += OnSession;
        Services.Settings.PropertyChanged += OnSettings;
        _pairing.Tokens.Changed += OnTokensChanged;
        Refresh();
    }

    public LanPairFlowViewModel Pair { get; }
    public IReadOnlyList<string> AccessModes => ModeNames;
    public ObservableCollection<LanTokenItem> Tokens { get; } = [];
    public ObservableCollection<LanBarItem> Bars { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTitle), nameof(ActiveText), nameof(ActiveIcon), nameof(IsConnected), nameof(IsUsb), nameof(IsLan), nameof(CanManage),
        nameof(ShowNeedsUsb), nameof(ShowPairCard), nameof(ShowTokens), nameof(ShowTokensUnsupported), nameof(ShowKeyArea))]
    public partial TransportKind? Transport { get; private set; }

    [ObservableProperty] public partial string ActiveAddress { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveText), nameof(PairButtonText))]
    public partial bool IsPaired { get; private set; }
    [ObservableProperty] public partial bool TokenInMemory { get; private set; }
    [ObservableProperty] public partial string BarWifiText { get; private set; } = "";
    [ObservableProperty] public partial bool BarOnWifi { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeHelp), nameof(ShowOpenWarning), nameof(ShowKeyArea), nameof(AccessKnown), nameof(KeyStatusText))]
    public partial HttpAccessInfo? Access { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeHelp), nameof(ShowOpenWarning), nameof(ShowKeyArea))]
    public partial int ModeIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowKeyArea), nameof(ShowKeyButton))]
    public partial bool KeyEditorOpen { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyError), nameof(CanSaveKey))]
    public partial string NewKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveKey))]
    public partial bool IsSavingAccess { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTokensEmpty))]
    public partial bool TokensLoaded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBarsEmpty))]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBarsEmpty))]
    public partial bool SearchStarted { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualError))]
    public partial string ManualAddress { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManualError))]
    public partial string? ManualProblem { get; private set; }

    /// <summary>Raised to ask the view to scroll to the discovery list.</summary>
    public event EventHandler? ScrollToDiscoveryRequested;

    public bool IsAdvanced => Services.Settings.AdvancedMode;
    public bool IsConnected => Transport is not null;
    public bool IsUsb => Transport == TransportKind.Usb;
    public bool IsLan => Transport == TransportKind.Lan;
    public bool CanManage => Transport is TransportKind.Usb or TransportKind.Ble;
    public bool ShowNeedsUsb => !CanManage;
    public bool ShowPairCard => CanManage;
    public bool TokensSupported => Session.Capabilities?.AccessTokens ?? false;
    public bool ShowTokens => IsAdvanced && IsConnected && TokensSupported;
    public bool ShowTokensUnsupported => IsAdvanced && IsConnected && Session.Capabilities is not null && !TokensSupported;
    public bool ShowTokensEmpty => TokensLoaded && Tokens.Count == 0;
    public bool ShowBarsEmpty => SearchStarted && !IsSearching && Bars.Count == 0;
    public bool AccessKnown => Access is not null;
    public string PairButtonText => IsPaired ? LanStrings.PairAgain : LanStrings.PairStart;

    public string ActiveIcon => Transport switch
    {
        TransportKind.Usb => "Icon.Usb",
        TransportKind.Lan => "Icon.Wifi",
        TransportKind.Ble => "Icon.Bluetooth",
        _ => "Icon.Network",
    };

    public string ActiveTitle => Transport switch
    {
        TransportKind.Usb => LanStrings.ActiveUsb,
        TransportKind.Lan => LanStrings.ActiveLan,
        TransportKind.Ble => LanStrings.ActiveBle,
        _ => LanStrings.ActiveNone,
    };

    public string ActiveText => Transport switch
    {
        TransportKind.Usb => IsPaired ? LanStrings.ActiveUsbPairedText : LanStrings.ActiveUsbText,
        TransportKind.Lan => LanStrings.ActiveLanText,
        TransportKind.Ble => LanStrings.ActiveBleText,
        _ => LanStrings.ActiveNoneText,
    };

    public string ModeHelp => ModeIndex switch
    {
        0 => LanStrings.AccessOffHelp,
        1 => LanStrings.AccessOpenHelp,
        2 => LanStrings.AccessPasswordHelp,
        _ => "",
    };

    public bool ShowOpenWarning => ModeIndex == 1;
    public bool ShowKeyArea => ModeIndex == 2 && CanManage;
    public bool ShowKeyButton => !KeyEditorOpen;
    public string KeyStatusText => Access is { Mode: AccessMode.Key, KeyValid: true } ? LanStrings.AccessKeyKnown : LanStrings.AccessKeyRule;
    public string? KeyError => NewKey.Length == 0 || AccessKeys.IsValidKey(NewKey) ? null : LanStrings.AccessKeyInvalid;
    public bool CanSaveKey => AccessKeys.IsValidKey(NewKey) && !IsSavingAccess;
    public string? ManualError => ManualProblem;

    public override bool IsReadyForScreenshot => IsLoaded && !IsBusy && !Pair.IsRunning && _loads == 0;

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        Refresh();
        IsBusy = true;
        await LoadAsync(ct);
        IsBusy = false;
        if (Services.Options.Simulator && Services.Options.Demo is { } demo) await RunDemoAsync(demo);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (!Session.IsConnected) return;
        _loads++;
        try { await LoadCoreAsync(ct); }
        finally { _loads--; }
    }

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        var access = await Session.RunAsync((c, t) => c.Access.GetAsync(t), toastErrors: false, ct: ct);
        SetAccess(access);
        var wifi = await Session.RunAsync((c, t) => c.Wifi.GetStatusAsync(t), toastErrors: false, ct: ct);
        if (wifi is not null)
        {
            BarOnWifi = wifi.State == WifiState.Connected;
            BarWifiText = BarOnWifi
                ? string.Format(CultureInfo.CurrentCulture, LanStrings.ChipBarOnWifi, wifi.Ssid) + (wifi.IpConfig?.Address is { Length: > 0 } a ? $", {a}" : "")
                : LanStrings.ChipBarOffWifi;
        }
        if (ShowTokens) await LoadTokensAsync(ct);
    }

    private void SetAccess(HttpAccessInfo? access)
    {
        Access = access;
        _syncingMode = true;
        ModeIndex = access?.Mode switch
        {
            AccessMode.Disabled => 0,
            AccessMode.Enabled => 1,
            AccessMode.Key => 2,
            _ => -1,
        };
        _syncingMode = false;
    }

    private async Task LoadTokensAsync(CancellationToken ct)
    {
        var list = await Session.RunAsync((c, t) => c.Access.ListTokensAsync(t), toastErrors: false, ct: ct);
        Tokens.Clear();
        var mine = _pairing.Tokens.ShortId(CurrentSerial);
        if (list is not null)
            foreach (var t in list.Tokens.OrderByDescending(t => t.CreatedAt))
                Tokens.Add(new LanTokenItem(t, mine is not null && t.ShortId == mine, this));
        TokensLoaded = list is not null;
        OnPropertyChanged(nameof(ShowTokensEmpty));
    }

    private string? CurrentSerial => Session.CurrentDevice?.SerialNumber ?? Session.DeviceStatus?.Device?.SerialNumber;

    private Uri? LanAddressFor(WifiStatus wifi) =>
        Program.Simulator is { } sim ? new Uri($"http://localhost:{new Uri(sim.Url).Port}/") : LanPairing.DefaultLanAddress(wifi);

    private void Refresh()
    {
        Transport = Session.IsConnected ? Session.Endpoint?.Transport : null;
        ActiveAddress = Session.IsConnected && Session.Endpoint is { } ep ? ep.BaseUri.Authority : "";
        var serial = CurrentSerial;
        IsPaired = _pairing.Tokens.Has(serial);
        TokenInMemory = IsPaired && !_pairing.Tokens.CanPersist;
        if (!Session.IsConnected)
        {
            Access = null;
            BarWifiText = "";
            Tokens.Clear();
            TokensLoaded = false;
        }
        RebuildBars();
        OnPropertyChanged(nameof(ShowTokens));
        OnPropertyChanged(nameof(ShowTokensUnsupported));
        OnPropertyChanged(nameof(ShowKeyArea));
    }

    private void RebuildBars()
    {
        Bars.Clear();
        var current = Session.CurrentDevice;
        foreach (var d in Session.Devices)
        {
            if (d.Endpoints.FirstOrDefault(e => e.Transport == TransportKind.Lan) is not { } lan) continue;
            var isCurrent = current?.Key == d.Key && Session.IsLan;
            var isThis = current?.Key == d.Key;
            var status = isCurrent ? LanStrings.FindCurrent
                : isThis ? LanStrings.FindStandby
                : _pairing.Tokens.Find(d.SerialNumber, d.UsbMac) is not null || !string.IsNullOrEmpty(lan.Token) ? LanStrings.FindStatusPaired
                : lan.IsIdentified ? LanStrings.FindStatusOpen
                : LanStrings.FindStatusUnknown;
            Bars.Add(new LanBarItem(d, lan, status, isCurrent, isThis && !isCurrent, this));
        }
        OnPropertyChanged(nameof(ShowBarsEmpty));
    }

    partial void OnModeIndexChanged(int oldValue, int newValue)
    {
        if (_syncingMode || newValue < 0 || Access is null) return;
        _ = ApplyModeAsync(oldValue, newValue);
    }

    private async Task ApplyModeAsync(int oldIndex, int index)
    {
        if (!CanManage)
        {
            Revert(oldIndex);
            return;
        }
        switch (index)
        {
            case 0:
                if (!await Dialogs.ConfirmAsync(LanStrings.AccessOffConfirmTitle, LanStrings.AccessOffConfirmText, LanStrings.AccessOffConfirm, destructive: true))
                {
                    Revert(oldIndex);
                    return;
                }
                await SetModeAsync(AccessMode.Disabled, null);
                break;
            case 1:
                if (!await Dialogs.ConfirmAsync(LanStrings.AccessOpenConfirmTitle, LanStrings.AccessOpenConfirmText, LanStrings.AccessOpenConfirm, destructive: true))
                {
                    Revert(oldIndex);
                    return;
                }
                await SetModeAsync(AccessMode.Enabled, null);
                break;
            case 2:
                if (Access is { Mode: AccessMode.Key }) return;
                NewKey = LanPairing.GenerateKey();
                KeyEditorOpen = true;
                break;
        }
    }

    private void Revert(int index)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _syncingMode = true;
            ModeIndex = index;
            _syncingMode = false;
        });
    }

    private async Task<bool> SetModeAsync(AccessMode mode, string? key)
    {
        IsSavingAccess = true;
        var ok = await Session.RunAsync((c, t) => c.Access.SetAsync(mode, key, t), ct: PageToken);
        IsSavingAccess = false;
        var access = await Session.RunAsync((c, t) => c.Access.GetAsync(t), toastErrors: false, ct: PageToken);
        SetAccess(access);
        if (ok) Dialogs.ShowToast(key is null ? LanStrings.AccessModeSaved : LanStrings.AccessKeySaved, ToastKind.Success);
        return ok;
    }

    [RelayCommand]
    private void OpenKeyEditor()
    {
        NewKey = LanPairing.GenerateKey();
        KeyEditorOpen = true;
    }

    [RelayCommand]
    private void GenerateKey() => NewKey = LanPairing.GenerateKey();

    [RelayCommand]
    private void CancelKey()
    {
        KeyEditorOpen = false;
        NewKey = "";
        if (Access is { } a && a.Mode != AccessMode.Key) SetAccess(a);
    }

    [RelayCommand]
    private async Task SaveKey()
    {
        if (!CanSaveKey || !CanManage) return;
        if (await SetModeAsync(AccessMode.Key, NewKey))
        {
            KeyEditorOpen = false;
            NewKey = "";
        }
    }

    [RelayCommand]
    private void GoConnect() => Navigation.Navigate(PageIds.Connect);

    [RelayCommand]
    private void GoWifi() => Navigation.Navigate(PageIds.Wifi);

    private async Task OnPairedAsync(DeviceEndpoint ep)
    {
        var named = ep with { Name = Session.DisplayName };
        Session.Connections.AddOrUpdateEndpoint(named);
        LanModule.RememberHost(Services, named);
        LanModule.StartDiscovery(Services);
        Refresh();
        if (ShowTokens) await LoadTokensAsync(PageToken);
    }

    private void OnPairChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LanPairFlowViewModel.State))
        {
            if (Pair.ShowResult) _ = LoadAsync(PageToken);
            Refresh();
        }
    }

    [RelayCommand]
    private async Task RefreshTokens() => await LoadTokensAsync(PageToken);

    [RelayCommand]
    private async Task RevokeToken(LanTokenItem? item)
    {
        if (item is null) return;
        var ok = await Dialogs.ConfirmAsync(string.Format(CultureInfo.CurrentCulture, LanStrings.TokenRevokeTitle, item.Name),
            item.IsThisPc ? LanStrings.TokenRevokeSelfText : LanStrings.TokenRevokeText, LanStrings.TokenRevoke, destructive: true);
        if (!ok) return;
        var serial = CurrentSerial;
        var result = await Session.RunAsync<string>(async (c, t) =>
        {
            try
            {
                await c.Access.RevokeTokenAsync(item.Token.ShortId, t);
                return "";
            }
            catch (BusyBarForbiddenException) { return LanStrings.TokensForbiddenOther; }
        }, ct: PageToken);
        if (result is null) return;
        if (result.Length > 0)
        {
            Dialogs.ShowToast(result, ToastKind.Warning);
            return;
        }
        Dialogs.ShowToast(LanStrings.TokenRevoked, ToastKind.Success);
        if (item.IsThisPc && serial is not null) _pairing.Tokens.Forget(serial);
        if (Session.IsConnected) await LoadTokensAsync(PageToken);
    }

    [RelayCommand]
    private async Task RevokeAll()
    {
        var ok = await Dialogs.ConfirmAsync(LanStrings.TokensRevokeAllTitle, LanStrings.TokensRevokeAllText, LanStrings.TokensRevokeAll, destructive: true);
        if (!ok) return;
        var serial = CurrentSerial;
        var result = await Session.RunAsync<string>(async (c, t) =>
        {
            try
            {
                await c.Access.RevokeAllTokensAsync(t);
                return "";
            }
            catch (BusyBarForbiddenException) { return LanStrings.TokensForbiddenAll; }
        }, ct: PageToken);
        if (result is null) return;
        if (result.Length > 0)
        {
            Dialogs.ShowToast(result, ToastKind.Warning);
            return;
        }
        Dialogs.ShowToast(LanStrings.TokensRevokedAll, ToastKind.Success);
        if (serial is not null) _pairing.Tokens.Forget(serial);
        if (Session.IsConnected) await LoadTokensAsync(PageToken);
    }

    [RelayCommand]
    private async Task Search()
    {
        SearchStarted = true;
        IsSearching = true;
        LanModule.StartDiscovery(Services);
        try
        {
            if (Session.Mdns is { } m) await m.ScanOnceAsync(PageToken);
            else await Task.Delay(1500, PageToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
        IsSearching = false;
        RebuildBars();
    }

    [RelayCommand]
    private async Task ConnectBar(LanBarItem? item)
    {
        if (item is null || item.IsCurrent) return;
        if (item.Lan.IsIdentified && (!string.IsNullOrEmpty(item.Lan.Token) || item.Status == LanStrings.FindStatusOpen) && !item.IsThisBar)
        {
            await Session.SelectDeviceAsync(item.Device);
            return;
        }
        await OpenConnectSheetAsync(item.Lan.BaseUri, item.Name, _pairing.Tokens.Find(item.Device.SerialNumber, item.Device.UsbMac), null);
    }

    [RelayCommand]
    private async Task ConnectManual()
    {
        var parsed = EndpointValidator.Parse(ManualAddress);
        if (!parsed.IsValid || parsed.BaseUri is null)
        {
            ManualProblem = parsed.Error;
            return;
        }
        if (LooksLikeBadIp(ManualAddress))
        {
            ManualProblem = LanStrings.ManualBadIp;
            return;
        }
        ManualProblem = null;
        await OpenConnectSheetAsync(parsed.BaseUri, null, null, ManualAddress.Trim());
    }

    partial void OnManualAddressChanged(string value) => ManualProblem = null;

    private static bool LooksLikeBadIp(string text)
    {
        var host = text.Trim();
        if (host.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) host = host[7..];
        host = host.Split(':', '/')[0];
        return host.Length > 0 && host.All(c => char.IsAsciiDigit(c) || c == '.')
            && !(System.Net.IPAddress.TryParse(host, out var ip) && host.Count(c => c == '.') == 3 && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
    }

    internal async Task<LanConnectViewModel> OpenConnectSheetAsync(Uri baseUri, string? name, string? storedToken, string? manualText, bool wait = true)
    {
        var vm = new LanConnectViewModel(_pairing, baseUri, name, storedToken, ep => OnLanConnectedAsync(name is null ? ep : ep with { Name = name }, manualText), r => Dialogs.CloseSheet(r));
        var sheet = Dialogs.ShowSheetAsync(vm.Title, vm, maxWidth: 480);
        await vm.StartAsync(PageToken);
        if (wait) await sheet;
        return vm;
    }

    private async Task OnLanConnectedAsync(DeviceEndpoint ep, string? manualText)
    {
        DeviceEndpoint added = ep;
        if (manualText is not null)
        {
            try { added = await Session.Connections.AddManualEndpointAsync(manualText, ep.Token, PageToken); }
            catch (Exception) { Session.Connections.AddOrUpdateEndpoint(ep); }
        }
        else Session.Connections.AddOrUpdateEndpoint(ep);
        LanModule.RememberHost(Services, added);
        if (added.Name is null && ep.Name is not null) added = added with { Name = ep.Name };
        if (added.SerialNumber is { } serial && Session.Connections.FindBySerial(serial) is { } device && Session.CurrentDevice?.Key != device.Key)
            await Session.SelectDeviceAsync(device);
        Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, LanStrings.Connected, added.Name ?? added.BaseUri.Authority), ToastKind.Success);
        Refresh();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DeviceSession.Status) or nameof(DeviceSession.Endpoint):
                var was = Transport;
                Refresh();
                if (Session.IsConnected && was != Transport) _ = LoadAsync(PageToken);
                break;
            case nameof(DeviceSession.Devices) or nameof(DeviceSession.CurrentDevice):
                RebuildBars();
                break;
            case nameof(DeviceSession.Capabilities):
                OnPropertyChanged(nameof(ShowTokens));
                OnPropertyChanged(nameof(ShowTokensUnsupported));
                break;
        }
    }

    private void OnTokensChanged(object? sender, EventArgs e) => Refresh();

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsService.AdvancedMode)) return;
        OnPropertyChanged(nameof(IsAdvanced));
        OnPropertyChanged(nameof(ShowTokens));
        OnPropertyChanged(nameof(ShowTokensUnsupported));
        if (ShowTokens && !TokensLoaded) _ = LoadTokensAsync(PageToken);
    }

    private async Task RunDemoAsync(string demo)
    {
        var sim = Program.Simulator;
        if (!demo.StartsWith("lan-sheet", StringComparison.Ordinal))
        {
            for (var i = 0; i < 100 && !Session.IsConnected; i++) await Task.Delay(100);
            await LoadAsync(PageToken);
        }
        switch (demo)
        {
            case "lan-pair":
                await Pair.StartCommand.ExecuteAsync(null);
                if (Pair.NeedsKey) await Pair.ContinueCommand.ExecuteAsync(null);
                break;
            case "lan-key":
                await Pair.StartCommand.ExecuteAsync(null);
                break;
            case "lan-open":
                _syncingMode = true;
                ModeIndex = 1;
                _syncingMode = false;
                break;
            case "lan-password":
                ModeIndex = 2;
                break;
            case "lan-discovery":
                Session.Connections.Attach(DemoMdnsBrowser.Sample(), _pairing.Tokens.Provide, identify: false);
                SearchStarted = true;
                ManualAddress = "192.0.2.300";
                await ConnectManualCommand.ExecuteAsync(null);
                await Task.Delay(300);
                ScrollToDiscoveryRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "lan-switched":
                await Pair.StartCommand.ExecuteAsync(null);
                if (Pair.NeedsKey) await Pair.ContinueCommand.ExecuteAsync(null);
                if (Session.Endpoint is { Transport: TransportKind.Usb } usb) Session.Connections.RemoveEndpoint(usb.BaseUri);
                for (var i = 0; i < 60 && !Session.IsLan; i++) await Task.Delay(100);
                await Task.Delay(800);
                break;
            case "lan-sheet-locked" or "lan-sheet-wrong" or "lan-sheet-ask" or "lan-sheet-ok":
                if (sim is null) return;
                lock (sim.State.Sync)
                {
                    sim.State.Transport = "wifi";
                    sim.State.AccessMode = demo == "lan-sheet-locked" ? "disabled" : "key";
                    sim.State.AccessKey = "demo1234";
                }
                var vm = await OpenConnectSheetAsync(new Uri($"http://localhost:{new Uri(sim.Url).Port}/"), "BUSY Bar SIM", null, null, wait: false);
                if (demo == "lan-sheet-wrong")
                {
                    vm.Secret = "letmein1";
                    await vm.SubmitCommand.ExecuteAsync(null);
                }
                else if (demo == "lan-sheet-ok")
                {
                    vm.Secret = "demo1234";
                    await vm.SubmitCommand.ExecuteAsync(null);
                }
                break;
        }
    }

    public override void Dispose()
    {
        Pair.PropertyChanged -= OnPairChanged;
        Session.PropertyChanged -= OnSession;
        Services.Settings.PropertyChanged -= OnSettings;
        _pairing.Tokens.Changed -= OnTokensChanged;
        base.Dispose();
    }
}
