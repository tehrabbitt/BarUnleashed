// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Pages.Home;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Timer;

public static class TimerPage
{
    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<TimerPageView, TimerPageViewModel>(PageIds.Timer, Strings.PageTimer, "Icon.Timer", 20, s => new TimerPageViewModel(s))
        with { HomeTileText = Strings.HomeTileTimer, FullBleed = true };
}

public sealed partial class ProfileCardViewModel(TimerPageViewModel owner, ProfileSlot slot) : ObservableObject
{
    public TimerPageViewModel Owner { get; } = owner;
    public ProfileSlot Slot { get; } = slot;
    public string SlotName => Slot == ProfileSlot.Busy ? Strings.TimerSlotBusy : Strings.TimerSlotCustom;
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Summary { get; set; } = Strings.TimerProfileUnknown;
    [ObservableProperty] public partial string ThemeName { get; set; } = "";
    [ObservableProperty] public partial string TypeIcon { get; set; } = "Icon.Timer";
}

public sealed partial class TimerPageViewModel : PageViewModel
{
    public TimerPageViewModel(AppServices services) : base(services)
    {
        Busy = new ProfileCardViewModel(this, ProfileSlot.Busy);
        Custom = new ProfileCardViewModel(this, ProfileSlot.Custom);
        Timer.PropertyChanged += OnTimer;
        Session.PropertyChanged += OnSession;
        RefreshProfiles();
        RefreshState();
    }

    public TimerFacade Timer => Services.Timer;
    public TimerSettingsEditorViewModel Quick { get; } = new();
    public ProfileCardViewModel Busy { get; }
    public ProfileCardViewModel Custom { get; }

    [ObservableProperty] public partial bool ShowRunning { get; private set; }
    [ObservableProperty] public partial string Background { get; private set; } = "Brush.WorkGradient";
    [ObservableProperty] public partial string ClockWarning { get; private set; } = "";
    [ObservableProperty] public partial bool IsConnected { get; private set; }

    public bool IsRunning => Timer.State == TimerUiState.Running;
    public bool IsPaused => Timer.State == TimerUiState.Paused;
    public bool IsCountdown => !Timer.IsInfinite && Timer.State is TimerUiState.Running or TimerUiState.Paused;
    public bool IsOpenEnded => Timer.IsInfinite && Timer.State is TimerUiState.Running or TimerUiState.Paused;
    public bool IsLive => Timer.State is TimerUiState.Running or TimerUiState.Paused;
    public bool IsPhaseEnded => Timer.State == TimerUiState.PhaseEnded;
    public bool IsSessionEnded => Timer.State == TimerUiState.SessionEnded;
    public bool CanSkip => Timer.IsInterval;
    public bool HasClockWarning => ClockWarning.Length > 0;
    public string SkipText => Timer.Phase == TimerPhase.Rest ? Strings.TimerSkipToWork : Strings.TimerSkipToRest;
    public string PhaseEndTitle => Timer.PhaseEndedAfterWork
        ? string.Format(CultureInfo.CurrentCulture, Strings.TimerWorkDoneTitle, Timer.CompletedCycle)
        : Strings.TimerRestDoneTitle;
    public string PhaseEndText => Timer.PhaseEndedAfterWork
        ? Strings.TimerWorkDoneText
        : string.Format(CultureInfo.CurrentCulture, Strings.TimerRestDoneText, Timer.CompletedCycle + 1);
    public string PhaseEndAction => Timer.PhaseEndedAfterWork ? Strings.TimerStartRest : Strings.TimerStartWork;
    public string StatusLine => IsPaused ? Strings.TimerPaused : Timer.View.IsLastPhase && Timer.IsInterval ? Strings.TimerLastPhase : "";

    public override bool IsReadyForScreenshot => IsLoaded && (!Session.IsConnected || Timer.State != TimerUiState.Idle || Timer.BusyProfile is not null);

    protected override Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        RefreshProfiles();
        return Task.CompletedTask;
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.ClockMismatch) or nameof(DeviceSession.ClockOffset) or nameof(DeviceSession.Status))
            RefreshState();
    }

    private void OnTimer(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TimerFacade.BusyProfile) or nameof(TimerFacade.CustomProfile):
                RefreshProfiles();
                break;
            case nameof(TimerFacade.State) or nameof(TimerFacade.Phase) or nameof(TimerFacade.View):
                RefreshState();
                break;
        }
    }

    private void RefreshState()
    {
        IsConnected = Session.IsConnected;
        var t = Timer;
        ShowRunning = t.State is TimerUiState.Running or TimerUiState.Paused or TimerUiState.PhaseEnded or TimerUiState.SessionEnded;
        Background = t.State switch
        {
            TimerUiState.SessionEnded => "Brush.FinishedGradient",
            TimerUiState.PhaseEnded => t.PhaseEndedAfterWork ? "Brush.RestGradient" : "Brush.WorkGradient",
            _ when t.Phase == TimerPhase.Rest => "Brush.RestGradient",
            _ => "Brush.WorkGradient",
        };
        ClockWarning = Session.IsConnected && Session.ClockMismatch && Session.ClockOffset is { } off
            ? string.Format(CultureInfo.CurrentCulture, Strings.TimerClockWarning, SessionBanners.FormatOffset(off))
            : "";
        foreach (var n in new[]
        {
            nameof(IsRunning), nameof(IsPaused), nameof(IsCountdown), nameof(IsOpenEnded), nameof(IsLive), nameof(IsPhaseEnded),
            nameof(IsSessionEnded), nameof(CanSkip), nameof(HasClockWarning), nameof(SkipText), nameof(PhaseEndTitle),
            nameof(PhaseEndText), nameof(PhaseEndAction), nameof(StatusLine),
        }) OnPropertyChanged(n);
    }

    private void RefreshProfiles()
    {
        Fill(Busy, Timer.BusyProfile, TimerLimits.DefaultBusyTheme);
        Fill(Custom, Timer.CustomProfile, TimerLimits.DefaultCustomTheme);
        if (Timer.BusyProfile is { } p && !_quickLoaded)
        {
            Quick.Load(p);
            _quickLoaded = true;
        }
        OnPropertyChanged(nameof(IsReadyForScreenshot));
    }

    private bool _quickLoaded;

    private static void Fill(ProfileCardViewModel card, BusyProfile? p, string defaultTheme)
    {
        card.Title = string.IsNullOrWhiteSpace(p?.Title) ? card.SlotName : p!.Title;
        card.Summary = HomePageViewModel.ProfileSummary(p);
        card.ThemeName = ThemeOption.From(p?.BusyBarSettings.Theme ?? defaultTheme).Name;
        card.TypeIcon = p?.TimerSettings.Type switch
        {
            TimerType.Interval => "Icon.Timer",
            TimerType.Simple => "Icon.Hourglass",
            _ => "Icon.Infinity",
        };
    }

    [RelayCommand]
    private Task Start() => Quick.Type switch
    {
        TimerType.Simple => Timer.StartSimpleAsync(TimeSpan.FromMinutes(Quick.TotalMinutes), Quick.ToBarSettings()),
        TimerType.Interval => Timer.StartIntervalAsync(Quick.ToTimerSettings(), Quick.ToBarSettings()),
        _ => Timer.StartInfiniteAsync(Quick.ToBarSettings()),
    };

    [RelayCommand] private Task StartProfile(ProfileCardViewModel card) => Timer.StartProfileAsync(card.Slot);

    [RelayCommand]
    private async Task EditProfile(ProfileCardViewModel card)
    {
        var basis = card.Slot == ProfileSlot.Busy ? Timer.BusyProfile : Timer.CustomProfile;
        var vm = new TimerProfileEditorViewModel(Services, card.Slot, basis);
        await Dialogs.ShowSheetAsync(string.Format(CultureInfo.CurrentCulture, Strings.TimerEditProfile, card.SlotName), vm, 600);
    }

    [RelayCommand] private Task TogglePause() => Timer.TogglePauseAsync();
    [RelayCommand] private Task Skip() => Timer.SkipAsync();
    [RelayCommand] private Task RestartPhase() => Timer.RestartPhaseAsync();
    [RelayCommand] private Task AddTime() => Timer.AddTimeAsync(TimeSpan.FromMinutes(5));
    [RelayCommand] private Task Stop() => Timer.StopAsync();
    [RelayCommand] private Task StartNextPhase() => Timer.ResumeAsync();
    [RelayCommand] private void Finish() => Timer.Finish();
    [RelayCommand] private Task RunAgain() => Timer.RunAgainAsync();
    [RelayCommand] private Task SetClock() => Session.SetDeviceClockAsync();

    public override void Dispose()
    {
        Timer.PropertyChanged -= OnTimer;
        Session.PropertyChanged -= OnSession;
        base.Dispose();
    }
}
