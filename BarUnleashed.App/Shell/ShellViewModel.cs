// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using BarUnleashed.App.Pages;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkDevice = BarUnleashed.Link.Discovery.KnownDevice;

namespace BarUnleashed.App.Shell;

public sealed partial class NavItemViewModel(PageDescriptor page, ShellViewModel shell) : ObservableObject
{
    public PageDescriptor Page { get; } = page;
    public string Title => Page.Title;
    public string Icon => Page.Icon;
    public bool IsAdvanced => Page.AdvancedOnly;
    [ObservableProperty] public partial bool IsSelected { get; set; }
    public ShellViewModel Shell { get; } = shell;
}

public sealed partial class DeviceItemViewModel(LinkDevice device, bool current, ShellViewModel shell) : ObservableObject
{
    public LinkDevice Device { get; } = device;
    public string Name => Device.Name ?? Device.SerialNumber ?? Device.Key;
    public string Detail => Device.HasUsb ? Strings.TransportUsb : Strings.TransportLan;
    public bool IsCurrent { get; } = current;
    public ShellViewModel Shell { get; } = shell;
}

public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel(AppServices services)
    {
        Services = services;
        Navigation.NavigationPages.CollectionChanged += (_, _) => RebuildNav();
        Navigation.PropertyChanged += OnNavigationChanged;
        Session.PropertyChanged += OnSessionChanged;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsService.AdvancedMode)) OnPropertyChanged(nameof(IsAdvanced));
        };
        Timer.Changed += (_, _) => UpdateTimerPill();
        RebuildNav();
        UpdateSession();
    }

    public AppServices Services { get; }
    public DeviceSession Session => Services.Session;
    public NavigationService Navigation => Services.Navigation;
    public DialogService Dialogs => Services.Dialogs;
    public SettingsService Settings => Services.Settings;
    public TimerFacade Timer => Services.Timer;

    public ObservableCollection<NavItemViewModel> NavItems { get; } = [];
    public ObservableCollection<DeviceItemViewModel> DeviceItems { get; } = [];

    [ObservableProperty] public partial bool IsCompact { get; set; }
    [ObservableProperty] public partial Control? CurrentView { get; private set; }
    [ObservableProperty] public partial string DeviceTitle { get; private set; } = Strings.NoDevice;
    [ObservableProperty] public partial string ConnectionText { get; private set; } = Strings.StatusSearching;
    [ObservableProperty] public partial string ConnectionDot { get; private set; } = "Brush.TextTertiary";
    [ObservableProperty] public partial string ConnectionIcon { get; private set; } = "Icon.Usb";
    [ObservableProperty] public partial bool ShowBattery { get; private set; }
    [ObservableProperty] public partial int? BatteryLevel { get; private set; }
    [ObservableProperty] public partial bool BatteryCharging { get; private set; }
    [ObservableProperty] public partial string BatteryText { get; private set; } = "";
    [ObservableProperty] public partial bool HasDevice { get; private set; }
    [ObservableProperty] public partial bool TimerPillVisible { get; private set; }
    [ObservableProperty] public partial string TimerPillText { get; private set; } = "";
    [ObservableProperty] public partial string TimerPillBrush { get; private set; } = "Brush.Work";

    public bool IsAdvanced
    {
        get => Settings.AdvancedMode;
        set => Settings.AdvancedMode = value;
    }

    public string AdvancedTip => IsAdvanced ? Strings.AdvancedOnTip : Strings.AdvancedOffTip;

    private void RebuildNav()
    {
        NavItems.Clear();
        foreach (var p in Navigation.NavigationPages)
            NavItems.Add(new NavItemViewModel(p, this) { IsSelected = p.Id == Navigation.CurrentId });
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(NavigationService.Current)) return;
        CurrentView = Navigation.Current?.View;
        foreach (var n in NavItems) n.IsSelected = n.Page.Id == Navigation.CurrentId;
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e) => UpdateSession();

    private void UpdateSession()
    {
        var s = Session;
        HasDevice = s.CurrentDevice is not null;
        DeviceTitle = HasDevice ? s.DisplayName : Strings.NoDevice;
        (ConnectionText, ConnectionDot) = s.Status switch
        {
            SessionStatus.Connected when s.IsClientLimit || s.StreamTrouble => ($"{TransportWord(s)}, {Strings.StatusNoLiveView}", "Brush.Warning"),
            SessionStatus.Connected => (TransportWord(s), "Brush.Success"),
            SessionStatus.Connecting => (Strings.StatusConnecting, "Brush.Warning"),
            SessionStatus.Waking => (Strings.StatusWaking, "Brush.Warning"),
            SessionStatus.NoAdapter or SessionStatus.DriverMissing => (Strings.StatusNoAdapter, "Brush.TextTertiary"),
            _ => (Strings.StatusSearching, "Brush.TextTertiary"),
        };
        ConnectionIcon = s.IsLan ? "Icon.Wifi" : "Icon.Usb";
        ShowBattery = s.IsConnected && (s.BatteryPercent is not null || s.Live.PowerKnown);
        BatteryLevel = s.BatteryPercent;
        BatteryCharging = s.IsCharging;
        BatteryText = s.BatteryPercent is { } p ? $"{p}%" : Strings.BatteryUnknown;

        var devices = s.Devices;
        if (DeviceItems.Count != devices.Count || DeviceItems.Select(d => d.Device.Key).Zip(devices.Select(d => d.Key)).Any(x => x.First != x.Second)
            || DeviceItems.Any(d => d.IsCurrent != (d.Device.Key == s.CurrentDevice?.Key)))
        {
            DeviceItems.Clear();
            foreach (var d in devices) DeviceItems.Add(new DeviceItemViewModel(d, d.Key == s.CurrentDevice?.Key, this));
        }
        OnPropertyChanged(nameof(HasNoDevices));
    }

    public bool HasNoDevices => DeviceItems.Count == 0;

    private static string TransportWord(DeviceSession s) => s.IsLan ? Strings.TransportLan : Strings.TransportUsb;

    private void UpdateTimerPill()
    {
        var t = Timer;
        TimerPillVisible = t.IsActive && Navigation.CurrentId != PageIds.Timer;
        TimerPillText = t.IsInfinite ? Strings.TimerPhaseBusy : t.RemainingText;
        TimerPillBrush = t.State != TimerUiState.Running ? "Brush.TextTertiary" : t.Phase == TimerPhase.Rest ? "Brush.Rest" : "Brush.Work";
    }

    partial void OnIsCompactChanged(bool value) { }

    [RelayCommand]
    private void Navigate(PageDescriptor page) => Navigation.Navigate(page.Id);

    [RelayCommand]
    private void OpenTimer() => Navigation.Navigate(PageIds.Timer);

    [RelayCommand]
    private async Task SelectDevice(DeviceItemViewModel item) => await Session.SelectDeviceAsync(item.Device);

    [RelayCommand]
    private void AddDevice() => Navigation.Navigate(PageIds.Connect);

    [RelayCommand]
    private void ToggleAdvanced()
    {
        IsAdvanced = !IsAdvanced;
        OnPropertyChanged(nameof(AdvancedTip));
    }
}
