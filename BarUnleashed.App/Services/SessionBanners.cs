// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using BarUnleashed.App.Pages;
using BarUnleashed.Link.Stream;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Services;

/// <summary>Turns session conditions into shell banners: stream failure, client limit, clock mismatch, update available.</summary>
public sealed class SessionBanners
{
    public const string StreamId = "core.stream";
    public const string ClientLimitId = "core.client-limit";
    public const string ClockId = "core.clock";
    public const string UpdateId = "core.update";

    private readonly AppServices _services;
    private string? _dismissedUpdate;

    public SessionBanners(AppServices services)
    {
        _services = services;
        services.Session.PropertyChanged += OnSessionChanged;
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    public static string FormatOffset(TimeSpan offset)
    {
        var d = offset.Duration();
        if (d.TotalHours >= 1) return string.Format(CultureInfo.InvariantCulture, "{0:0} h {1:0} min", Math.Floor(d.TotalHours), d.Minutes);
        if (d.TotalMinutes >= 1) return string.Format(CultureInfo.InvariantCulture, "{0:0} min {1:0} s", Math.Floor(d.TotalMinutes), d.Seconds);
        return string.Format(CultureInfo.InvariantCulture, "{0:0} s", Math.Round(d.TotalSeconds));
    }

    public void Refresh()
    {
        var s = _services.Session;
        var d = _services.Dialogs;
        var connected = s.IsConnected;

        if (connected && s.IsClientLimit)
            d.SetBanner(new BannerItem { Id = ClientLimitId, Title = Strings.BannerClientLimitTitle, Text = Strings.BannerClientLimitText, Kind = BannerKind.Warning });
        else d.ClearBanner(ClientLimitId);

        if (connected && s.StreamTrouble && !s.IsClientLimit && s.StreamState != StreamConnectionState.Connected)
            d.SetBanner(new BannerItem { Id = StreamId, Title = Strings.BannerStreamTitle, Text = Strings.BannerStreamText, Kind = BannerKind.Error });
        else d.ClearBanner(StreamId);

        if (connected && s.ClockMismatch && s.ClockOffset is { } off)
        {
            var text = string.Format(CultureInfo.CurrentCulture, Strings.BannerClockText, FormatOffset(off), off > TimeSpan.Zero ? Strings.Ahead : Strings.Behind);
            d.SetBanner(new BannerItem
            {
                Id = ClockId,
                Title = Strings.BannerClockTitle,
                Text = text,
                Kind = BannerKind.Warning,
                ActionText = Strings.BannerClockAction,
                ActionCommand = new AsyncRelayCommand(() => s.SetDeviceClockAsync()),
            });
        }
        else d.ClearBanner(ClockId);

        if (connected && s.AvailableUpdate is { } v && v != _dismissedUpdate)
        {
            d.SetBanner(new BannerItem
            {
                Id = UpdateId,
                Title = Strings.BannerUpdateTitle,
                Text = string.Format(CultureInfo.CurrentCulture, Strings.BannerUpdateText, v),
                Kind = BannerKind.Accent,
                ActionText = Strings.BannerUpdateAction,
                ActionCommand = new RelayCommand(() => _services.Navigation.Navigate(PageIds.Firmware)),
                CanDismiss = true,
                OnDismiss = () => _dismissedUpdate = v,
            });
        }
        else d.ClearBanner(UpdateId);
    }
}
