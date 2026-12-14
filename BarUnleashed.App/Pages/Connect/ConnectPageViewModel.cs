// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Connect;

public enum ConnectState { Searching, Plug, Driver, Waking, Connecting, Connected }

public static class ConnectPage
{
    public const string AutoContinue = "auto";

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<ConnectPageView, ConnectPageViewModel>(PageIds.Connect, Strings.PageConnect, "Icon.Usb", 5, s => new ConnectPageViewModel(s));
}

public sealed partial class ConnectPageViewModel : PageViewModel
{
    private bool _autoContinue;

    public ConnectPageViewModel(AppServices services) : base(services)
    {
        Session.PropertyChanged += OnSession;
        Update();
    }

    [ObservableProperty] public partial ConnectState State { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Text { get; private set; } = "";
    [ObservableProperty] public partial string? Detail { get; private set; }

    public bool IsSearching => State is ConnectState.Searching or ConnectState.Connecting;
    public bool IsPlug => State is ConnectState.Plug or ConnectState.Driver;
    public bool IsDriver => State == ConnectState.Driver;
    public bool IsWaking => State == ConnectState.Waking;
    public bool IsConnected => State == ConnectState.Connected;
    public bool ShowSteps => State is ConnectState.Plug or ConnectState.Driver or ConnectState.Searching;
    public bool LanAvailable => Navigation.IsRegistered(PageIds.FindLan);
    public bool BleAvailable => Navigation.IsRegistered(PageIds.Bluetooth);

    protected override Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        _autoContinue = parameter as string == ConnectPage.AutoContinue;
        Update();
        return Task.CompletedTask;
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.Status) or nameof(DeviceSession.UsbState) or nameof(DeviceSession.DisplayName))
        {
            Update();
            if (_autoContinue && State == ConnectState.Connected && Navigation.CurrentId == PageIds.Connect)
            {
                _autoContinue = false;
                Navigation.Navigate(PageIds.Home);
            }
        }
    }

    private void Update()
    {
        State = Session.Status switch
        {
            SessionStatus.Connected => ConnectState.Connected,
            SessionStatus.Connecting => ConnectState.Connecting,
            SessionStatus.Waking => ConnectState.Waking,
            SessionStatus.DriverMissing => ConnectState.Driver,
            SessionStatus.NoAdapter => ConnectState.Plug,
            _ => ConnectState.Searching,
        };
        (Title, Text) = State switch
        {
            ConnectState.Connected => (string.Format(CultureInfo.CurrentCulture, Strings.ConnectConnectedTitle, Session.DisplayName), Strings.ConnectConnectedText),
            ConnectState.Connecting => (Strings.ConnectSearchingTitle, Strings.StatusConnecting + "..."),
            ConnectState.Waking => (Strings.ConnectWakingTitle, Strings.ConnectWakingText),
            ConnectState.Plug or ConnectState.Driver => (Strings.ConnectPlugTitle, Strings.ConnectPlugText),
            _ => (Strings.ConnectSearchingTitle, Strings.ConnectSearchingText),
        };
        Detail = State == ConnectState.Waking && Session.UsbState.Detail is { Length: > 0 } d
            ? string.Format(CultureInfo.CurrentCulture, Strings.ConnectDetail, d)
            : null;
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(IsPlug));
        OnPropertyChanged(nameof(IsDriver));
        OnPropertyChanged(nameof(IsWaking));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(ShowSteps));
    }

    [RelayCommand] private void OpenDashboard() => Navigation.Navigate(PageIds.Home);
    [RelayCommand] private void Retry() => Session.ProbeNow();
    [RelayCommand] private void FindLan() => Navigation.Navigate(PageIds.FindLan);
    [RelayCommand] private void Bluetooth() => Navigation.Navigate(PageIds.Bluetooth);

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        base.Dispose();
    }
}
