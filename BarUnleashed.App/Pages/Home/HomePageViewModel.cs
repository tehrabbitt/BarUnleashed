// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link.Screen;
using BarUnleashed.Link.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Home;

public static class HomePage
{
    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<HomePageView, HomePageViewModel>(PageIds.Home, Strings.PageHome, "Icon.Home", 10, s => new HomePageViewModel(s));
}

public sealed class HomeTileViewModel(PageDescriptor page, HomePageViewModel owner)
{
    public PageDescriptor Page { get; } = page;
    public string Title => Page.Title;
    public string Text => Page.HomeTileText ?? "";
    public string Icon => Page.Icon;
    public bool IsSoon => Page.IsPlaceholder;
    public HomePageViewModel Owner { get; } = owner;
}

public sealed class SetupHintViewModel
{
    public required string Icon { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public required string ActionText { get; init; }
    public required IRelayCommand Command { get; init; }
}

public sealed partial class HomePageViewModel : PageViewModel
{
    private readonly IAsyncRelayCommand _setClock;
    private readonly IRelayCommand _openWifi;

    public HomePageViewModel(AppServices services) : base(services)
    {
        _setClock = new AsyncRelayCommand(() => Session.SetDeviceClockAsync());
        _openWifi = new RelayCommand(() => Navigation.Navigate(PageIds.Wifi));
        Session.PropertyChanged += OnSession;
        Services.Timer.Changed += OnTimer;
        Navigation.HomeTiles.CollectionChanged += (_, _) => RebuildTiles();
        RebuildTiles();
        Refresh();
    }

    public TimerFacade Timer => Services.Timer;
    public ObservableCollection<HomeTileViewModel> Tiles { get; } = [];
    public ObservableCollection<SetupHintViewModel> Hints { get; } = [];

    [ObservableProperty] public partial ScreenImage? Frame { get; private set; }
    [ObservableProperty] public partial string DeviceName { get; private set; } = "";
    [ObservableProperty] public partial bool IsConnected { get; private set; }
    [ObservableProperty] public partial string TransportText { get; private set; } = "";
    [ObservableProperty] public partial string WifiText { get; private set; } = "";
    [ObservableProperty] public partial bool WifiOn { get; private set; }
    [ObservableProperty] public partial string BatteryText { get; private set; } = "";
    [ObservableProperty] public partial int? BatteryLevel { get; private set; }
    [ObservableProperty] public partial bool Charging { get; private set; }
    [ObservableProperty] public partial string IdentityLine { get; private set; } = "";
    [ObservableProperty] public partial string TimerHeadline { get; private set; } = "";
    [ObservableProperty] public partial string TimerDetail { get; private set; } = "";
    [ObservableProperty] public partial bool TimerActive { get; private set; }
    [ObservableProperty] public partial bool TimerPaused { get; private set; }
    [ObservableProperty] public partial string TimerDot { get; private set; } = "Brush.TextTertiary";

    public bool HasHints => Hints.Count > 0;
    public bool IsAdvanced => Services.Settings.AdvancedMode;

    public override bool IsReadyForScreenshot => IsLoaded && (!IsConnected || Frame is not null);

    private void RebuildTiles()
    {
        Tiles.Clear();
        foreach (var p in Navigation.HomeTiles) Tiles.Add(new HomeTileViewModel(p, this));
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void OnTimer(object? sender, EventArgs e) => RefreshTimer();

    private void Refresh()
    {
        var s = Session;
        IsConnected = s.IsConnected;
        Frame = s.FrontImage;
        DeviceName = s.CurrentDevice is null ? Strings.HomeOfflineTitle : s.DisplayName;
        TransportText = s.IsConnected ? $"{(s.IsLan ? Strings.TransportLan : Strings.TransportUsb)} {Strings.StatusConnected.ToLowerInvariant()}" : Strings.StatusOffline;
        var wifi = s.Live.Wifi;
        WifiOn = wifi?.State == WifiLinkState.Connected;
        WifiText = WifiOn ? (wifi?.Ssid ?? Strings.StatusConnected) : Strings.WifiNotConnected;
        BatteryLevel = s.BatteryPercent;
        Charging = s.IsCharging;
        BatteryText = s.BatteryPercent is { } p ? (s.IsCharging ? $"{p}%, {Strings.Charging.ToLowerInvariant()}" : $"{p}%") : Strings.BatteryUnknown;
        var st = s.DeviceStatus;
        IdentityLine = st is null ? "" : string.Join("  /  ", new[]
        {
            st.Device?.OtpModel, st.Firmware?.Version is { } v ? "FW " + v : null, st.System?.ApiSemver is { } a ? "API " + a : null,
        }.Where(x => !string.IsNullOrEmpty(x)));

        Hints.Clear();
        if (s.IsConnected && s.ClockMismatch)
            Hints.Add(new SetupHintViewModel { Icon = "Icon.Clock", Title = Strings.HomeHintClockTitle, Text = Strings.HomeHintClockText, ActionText = Strings.BannerClockAction, Command = _setClock });
        if (s.IsConnected && s.Live.Wifi is { } w && w.State != WifiLinkState.Connected)
            Hints.Add(new SetupHintViewModel { Icon = "Icon.Wifi", Title = Strings.HomeHintWifiTitle, Text = Strings.HomeHintWifiText, ActionText = Strings.HomeHintWifiAction, Command = _openWifi });
        OnPropertyChanged(nameof(HasHints));
        OnPropertyChanged(nameof(IsAdvanced));
        RefreshTimer();
    }

    private void RefreshTimer()
    {
        var t = Timer;
        TimerActive = t.IsActive;
        TimerPaused = t.State is TimerUiState.Paused or TimerUiState.PhaseEnded;
        TimerHeadline = t.State switch
        {
            TimerUiState.Running when t.IsInfinite => Strings.HomeTimerInfinite,
            TimerUiState.Running => string.Format(CultureInfo.CurrentCulture, Strings.HomeTimerRunning, t.RemainingText),
            TimerUiState.Paused or TimerUiState.PhaseEnded => string.Format(CultureInfo.CurrentCulture, Strings.HomeTimerPaused, t.RemainingText),
            _ => Strings.HomeTimerIdle,
        };
        TimerDetail = t.IsActive ? string.Join("  /  ", new[] { t.PhaseLabel, t.CycleText, t.UntilText }.Where(x => !string.IsNullOrEmpty(x))) : ProfileSummary(t.BusyProfile);
        TimerDot = t.State != TimerUiState.Running ? "Brush.TextTertiary" : t.Phase == TimerPhase.Rest ? "Brush.Rest" : "Brush.Work";
    }

    public static string ProfileSummary(BusyProfile? p)
    {
        if (p is null) return Strings.TimerProfileUnknown;
        var t = p.TimerSettings;
        string Min(long? ms) => Controls.NumberStepper.FormatMinutes((int)((ms ?? 0) / 60000));
        return t.Type switch
        {
            TimerType.Simple => string.Format(CultureInfo.CurrentCulture, Strings.TimerProfileSummarySimple, Min(t.TotalTimeMs)),
            TimerType.Interval => string.Format(CultureInfo.CurrentCulture, Strings.TimerProfileSummaryInterval, Min(t.IntervalWorkMs), Min(t.IntervalRestMs), t.IntervalWorkCyclesCount ?? 0),
            _ => Strings.TimerProfileSummaryInfinite,
        };
    }

    [RelayCommand] private void OpenTile(HomeTileViewModel tile) => Navigation.Navigate(tile.Page.Id);
    [RelayCommand] private void OpenTimer() => Navigation.Navigate(PageIds.Timer);
    [RelayCommand] private void ConnectHelp() => Navigation.Navigate(PageIds.Connect);
    [RelayCommand] private Task StartBusy() => Timer.StartProfileAsync(ProfileSlot.Busy);
    [RelayCommand] private Task TogglePause() => Timer.TogglePauseAsync();

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        Services.Timer.Changed -= OnTimer;
        base.Dispose();
    }
}
