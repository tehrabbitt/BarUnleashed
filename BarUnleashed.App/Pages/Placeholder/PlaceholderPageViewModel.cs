// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.App.Services;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Placeholder;

public sealed partial class PlaceholderPageViewModel(AppServices services, string title, string icon) : PageViewModel(services)
{
    public string Title { get; } = title;
    public string Icon { get; } = icon;
    public string Headline => string.Format(CultureInfo.CurrentCulture, Strings.PlaceholderTitle, Title);

    [RelayCommand]
    private void GoHome() => Navigation.Navigate(PageIds.Home);
}
