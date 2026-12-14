// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Pages;

/// <summary>Well known page ids. Use these when linking to pages owned by other agents.</summary>
public static class PageIds
{
    public const string Connect = "connect";
    public const string Home = "home";
    public const string Timer = "timer";
    public const string Settings = "settings";
    public const string Wifi = "wifi";
    public const string Firmware = "firmware";
    public const string Draw = "draw";
    public const string Apps = "apps";
    public const string FindLan = "lan";
    public const string Bluetooth = "bluetooth";
    public const string Notifications = "notifications";
    public const string Presence = "presence";
    public const string Tools = "tools";
    public const string About = "about";
}

/// <summary>
/// One page of the shell. Build with <see cref="Create{TView,TViewModel}"/>.
/// </summary>
public sealed record PageDescriptor
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>Resource key of a StreamGeometry, for example "Icon.Timer".</summary>
    public required string Icon { get; init; }
    /// <summary>Position in the navigation rail and on the home page, lower first.</summary>
    public int Order { get; init; }
    /// <summary>Only listed while Advanced mode is on.</summary>
    public bool AdvancedOnly { get; init; }
    /// <summary>Listed in the side rail.</summary>
    public bool ShowInNavigation { get; init; } = true;
    /// <summary>Shown as a tile on the home page with this one line description (null: no tile).</summary>
    public string? HomeTileText { get; init; }
    /// <summary>Keep the page and its view model alive after navigating away.</summary>
    public bool KeepAlive { get; init; } = true;
    /// <summary>Reserved slot for a page another agent will add. Shows the placeholder page.</summary>
    public bool IsPlaceholder { get; init; }
    /// <summary>Show the page in a full-bleed host without the page padding and max width.</summary>
    public bool FullBleed { get; init; }

    public required Func<AppServices, PageViewModel> CreateViewModel { get; init; }
    public required Func<Control> CreateView { get; init; }

    public static PageDescriptor Create<TView, TViewModel>(string id, string title, string icon, int order, Func<AppServices, TViewModel> factory)
        where TView : Control, new()
        where TViewModel : PageViewModel => new()
        {
            Id = id,
            Title = title,
            Icon = icon,
            Order = order,
            CreateViewModel = factory,
            CreateView = static () => new TView(),
        };

    public static PageDescriptor Placeholder(string id, string title, string icon, int order, string? homeTileText = null) => new()
    {
        Id = id,
        Title = title,
        Icon = icon,
        Order = order,
        IsPlaceholder = true,
        ShowInNavigation = false,
        HomeTileText = homeTileText,
        CreateViewModel = s => new Placeholder.PlaceholderPageViewModel(s, title, icon),
        CreateView = static () => new Placeholder.PlaceholderPageView(),
    };
}
