// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Stream;
using WifiSecurity = BarUnleashed.Core.Models.WifiSecurity;
using IpMethod = BarUnleashed.Core.Models.IpMethod;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Wifi;

public static class WifiPage
{
    static WifiPage()
    {
        ViewRegistry.Register<WifiConnectViewModel, WifiConnectView>();
    }

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<WifiPageView, WifiPageViewModel>(PageIds.Wifi, WifiStrings.PageTitle, "Icon.Wifi", 40, s => new WifiPageViewModel(s))
        with { HomeTileText = WifiStrings.HomeTile };
}

public sealed class WifiNetworkItem(WifiNetwork network, WifiPageViewModel owner)
{
    public WifiNetwork Network { get; } = network;
    public WifiPageViewModel Owner { get; } = owner;
    public string Ssid => Network.Ssid;
    public int Level => SignalBars.FromRssi(Network.Rssi);
    public bool IsSupported => Network.Security is not (WifiSecurity.Unsupported or WifiSecurity.Unknown);
    public bool IsSecured => Network.Security != WifiSecurity.Open;
    public string SecurityText => !IsSupported ? WifiStrings.Unsupported : WifiPageViewModel.SecurityName(Network.Security);
    public string RssiText => $"{Network.Rssi} dBm";
}

public sealed partial class WifiPageViewModel : PageViewModel
{
    private bool _scanned;

    public WifiPageViewModel(AppServices services) : base(services)
    {
        Session.PropertyChanged += OnSession;
        Session.ChangeReceived += OnChange;
        Services.Settings.PropertyChanged += OnSettings;
        UpdateConnection();
    }

    public ObservableCollection<WifiNetworkItem> Networks { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWifiConnected), nameof(IsWifiDisconnected), nameof(IsWifiBusy), nameof(StatusTitle), nameof(StatusText),
        nameof(Ssid), nameof(IpText), nameof(SignalLevel), nameof(SignalText), nameof(SecurityText), nameof(ChannelText), nameof(BssidText),
        nameof(IpMethodText), nameof(ShowScanList), nameof(ShowScanBlocked), nameof(ScanBlockedText), nameof(StatusIcon))]
    public partial WifiStatus? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowScanList), nameof(ShowScanBlocked), nameof(ShowNoDevice), nameof(StatusTitle), nameof(StatusText), nameof(StatusIcon))]
    public partial bool IsConnected { get; private set; }

    [ObservableProperty] public partial bool ViaLan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsScanning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial string? ScanError { get; private set; }

    [ObservableProperty] public partial bool IsForgetting { get; private set; }

    public bool IsAdvanced => Services.Settings.AdvancedMode;
    public bool ShowNoDevice => !IsConnected;
    public bool IsWifiConnected => Status?.State == WifiState.Connected;
    public bool IsWifiBusy => Status?.State is WifiState.Connecting or WifiState.Disconnecting or WifiState.Reconnecting;
    public bool IsWifiDisconnected => Status?.State == WifiState.Disconnected;
    public bool ShowScanList => IsConnected && IsWifiDisconnected;
    public bool ShowScanBlocked => IsConnected && IsWifiConnected;
    public bool ShowEmpty => !IsScanning && Networks.Count == 0 && _scanned;

    public string StatusIcon => IsConnected && IsWifiConnected ? "Icon.Wifi" : "Icon.WifiOff";

    public string StatusTitle => !IsConnected ? WifiStrings.StatusNoDevice
        : Status is null ? WifiStrings.StatusUnknown
        : IsWifiConnected ? (Status.Ssid ?? WifiStrings.StatusConnected)
        : IsWifiBusy ? WifiStrings.StatusConnecting
        : WifiStrings.StatusDisconnected;

    public string StatusText => !IsConnected ? WifiStrings.StatusNoDeviceText
        : IsWifiConnected ? WifiStrings.StatusConnected
        : IsWifiDisconnected ? WifiStrings.StatusDisconnectedText : "";

    public string? Ssid => Status?.Ssid;
    public string IpText => Status?.IpConfig?.Address is { Length: > 0 } a ? a : "-";
    public int SignalLevel => SignalBars.FromRssi(Status?.Rssi);
    public string SignalText => SignalLevel switch
    {
        4 => WifiStrings.SignalExcellent,
        3 => WifiStrings.SignalGood,
        2 => WifiStrings.SignalFair,
        _ => WifiStrings.SignalWeak,
    } + (IsAdvanced && Status?.Rssi is { } r ? $"  {r} dBm" : "");
    public string SecurityText => Status?.Security is { } s ? SecurityName(s) : "-";
    public string ChannelText => Status?.Channel?.ToString(CultureInfo.InvariantCulture) ?? "-";
    public string BssidText => Status?.Bssid is { Length: > 0 } b ? b : "-";
    public string IpMethodText => Status?.IpConfig?.IpMethod == IpMethod.Static ? WifiStrings.IpStatic : WifiStrings.IpDhcp;
    public string ScanBlockedText => string.Format(CultureInfo.CurrentCulture, WifiStrings.ScanWhileConnectedText, Status?.Ssid);

    public override bool IsReadyForScreenshot => IsLoaded && (!IsConnected || (Status is not null && !IsScanning));

    public static string SecurityName(WifiSecurity s) => s switch
    {
        WifiSecurity.Open => WifiStrings.OpenNetwork,
        WifiSecurity.Wpa => "WPA",
        WifiSecurity.Wpa2 => "WPA2",
        WifiSecurity.Wep => "WEP",
        WifiSecurity.WpaWpa2 => "WPA/WPA2",
        WifiSecurity.Wpa3 => "WPA3",
        WifiSecurity.Wpa2Wpa3 => "WPA2/WPA3",
        _ => WifiStrings.Unsupported,
    };

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        UpdateConnection();
        IsBusy = true;
        await LoadAsync(scan: true, ct);
        IsBusy = false;
        if (Services.Options.Simulator && Services.Options.Demo is { } demo) await RunDemoAsync(demo);
    }

    private async Task LoadAsync(bool scan, CancellationToken ct)
    {
        if (!Session.IsConnected) return;
        var s = await Session.RunAsync((c, t) => c.Wifi.GetStatusAsync(t), toastErrors: false, ct: ct);
        if (s is not null) Status = s;
        if (scan && s?.State == WifiState.Disconnected) await ScanAsync(ct);
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        IsScanning = true;
        ScanError = null;
        var outcome = await Session.RunAsync<object>(async (c, t) =>
        {
            try { return await c.Wifi.ScanAsync(t); }
            catch (BusyBarApiException ex) { return ex; }
        }, toastErrors: false, ct: ct);
        IsScanning = false;
        _scanned = true;
        Networks.Clear();
        switch (outcome)
        {
            case WifiNetworkList list:
                foreach (var n in list.Networks.Where(n => n.Ssid.Length > 0).GroupBy(n => n.Ssid).Select(g => g.MaxBy(n => n.Rssi)!)
                             .OrderByDescending(n => n.Security is not (WifiSecurity.Unsupported or WifiSecurity.Unknown)).ThenByDescending(n => n.Rssi))
                    Networks.Add(new WifiNetworkItem(n, this));
                break;
            case BusyBarApiException ex when ex.ErrorIs("Scan not possible when connected"):
                await LoadAsync(scan: false, ct);
                break;
            default:
                ScanError = WifiStrings.ScanFailed;
                break;
        }
        OnPropertyChanged(nameof(ShowEmpty));
    }

    [RelayCommand]
    private async Task Refresh()
    {
        await LoadAsync(scan: false, PageToken);
        if (IsWifiDisconnected) await ScanAsync(PageToken);
    }

    [RelayCommand]
    private async Task Join(WifiNetworkItem? item)
    {
        if (item is null || !item.IsSupported) return;
        await OpenJoinSheetAsync(new WifiConnectViewModel(Services, item.Ssid, item.Network.Security));
    }

    [RelayCommand]
    private void GoConnect() => Navigation.Navigate(PageIds.Connect);

    [RelayCommand]
    private Task JoinHidden() => OpenJoinSheetAsync(new WifiConnectViewModel(Services, null, WifiSecurity.Wpa2));

    private async Task OpenJoinSheetAsync(WifiConnectViewModel vm)
    {
        var result = await Dialogs.ShowSheetAsync(vm.Title, vm, maxWidth: 500);
        if (result is true) await LoadAsync(scan: false, PageToken);
    }

    [RelayCommand]
    private async Task Forget()
    {
        if (Status?.Ssid is not { } ssid) return;
        var ok = await Dialogs.ConfirmAsync(string.Format(CultureInfo.CurrentCulture, WifiStrings.ForgetTitle, ssid),
            ViaLan ? WifiStrings.ForgetTextLan : WifiStrings.ForgetText, WifiStrings.ForgetConfirm, destructive: true);
        if (!ok) return;
        await LeaveAsync();
        Dialogs.ShowToast(WifiStrings.Forgotten, ToastKind.Success);
    }

    [RelayCommand]
    private async Task LeaveAndScan()
    {
        if (Status?.Ssid is not { } ssid) return;
        var ok = await Dialogs.ConfirmAsync(string.Format(CultureInfo.CurrentCulture, WifiStrings.ForgetTitle, ssid),
            ViaLan ? WifiStrings.ForgetTextLan : WifiStrings.ForgetText, WifiStrings.ScanWhileConnectedAction, destructive: true);
        if (!ok) return;
        await LeaveAsync();
    }

    private async Task LeaveAsync()
    {
        IsForgetting = true;
        await Session.RunAsync(async (c, t) =>
        {
            try { await c.Wifi.DisconnectAsync(t); }
            catch (BusyBarApiException ex) when (ex.ErrorIs("Already disconnected")) { }
        }, ct: PageToken);
        IsForgetting = false;
        for (var i = 0; i < 10 && Session.IsConnected; i++)
        {
            await LoadAsync(scan: false, PageToken);
            if (!IsWifiBusy) break;
            await Task.Delay(500, PageToken);
        }
        if (IsWifiDisconnected) await ScanAsync(PageToken);
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.Status) or nameof(DeviceSession.Endpoint)) UpdateConnection();
    }

    private void UpdateConnection()
    {
        var was = IsConnected;
        IsConnected = Session.IsConnected;
        ViaLan = Session.IsLan;
        if (!IsConnected)
        {
            Status = null;
            Networks.Clear();
            _scanned = false;
        }
        else if (!was)
        {
            _ = LoadAsync(scan: true, PageToken);
        }
    }

    private void OnChange(object? sender, StateChange e)
    {
        if (e is WifiChanged && !IsForgetting && Navigation.CurrentId == PageIds.Wifi) _ = LoadAsync(scan: false, PageToken);
    }

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.AdvancedMode))
        {
            OnPropertyChanged(nameof(IsAdvanced));
            OnPropertyChanged(nameof(SignalText));
        }
    }

    private async Task RunDemoAsync(string demo)
    {
        for (var i = 0; i < 100 && (!Session.IsConnected || Status is null || IsScanning || (IsWifiDisconnected && Networks.Count == 0)); i++) await Task.Delay(100);
        switch (demo)
        {
            case "wifi-join":
            case "wifi-wrong-password":
                if (Networks.FirstOrDefault(n => n.IsSecured && n.IsSupported) is not { } item) return;
                var vm = new WifiConnectViewModel(Services, item.Ssid, item.Network.Security);
                if (demo == "wifi-wrong-password") vm.ShowDemoError("hunter22");
                _ = Dialogs.ShowSheetAsync(vm.Title, vm, maxWidth: 500);
                break;
            case "wifi-hidden":
                var hidden = new WifiConnectViewModel(Services, null, WifiSecurity.Wpa2) { UseStaticIp = Services.Settings.AdvancedMode };
                if (hidden.UseStaticIp)
                {
                    hidden.StaticAddress = "192.168.1.50";
                    hidden.StaticGateway = "192.168.1.1";
                }
                _ = Dialogs.ShowSheetAsync(hidden.Title, hidden, maxWidth: 500);
                break;
            case "wifi-forget":
                _ = ForgetCommand.ExecuteAsync(null);
                break;
            case "wifi-lan":
                ViaLan = true;
                break;
        }
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        Session.ChangeReceived -= OnChange;
        Services.Settings.PropertyChanged -= OnSettings;
        base.Dispose();
    }
}
