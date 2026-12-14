// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Pages.About;
using BarUnleashed.App.Pages.Connect;
using BarUnleashed.App.Pages.Home;
using BarUnleashed.App.Pages.Timer;

namespace BarUnleashed.App.Pages;

/// <summary>
/// The single list of pages. To add a page: create Pages/&lt;Name&gt;/ with a view, a view model and its descriptor,
/// then add one line here. Replace a Placeholder line when you implement that page.
/// </summary>
public static class PageCatalog
{
    public static IReadOnlyList<PageDescriptor> All { get; } =
    [
        ConnectPage.Descriptor,
        HomePage.Descriptor,
        TimerPage.Descriptor,
        Settings.SettingsPage.Descriptor,
        Wifi.WifiPage.Descriptor,
        Firmware.FirmwarePage.Descriptor,
        Apps.AppsPage.Descriptor,
        Tools.ToolsPage.Descriptor,
        Lan.LanPage.Descriptor,
        PageDescriptor.Placeholder(PageIds.Bluetooth, Strings.PageBluetooth, "Icon.Bluetooth", 81),
        AboutPage.Descriptor,
    ];
}
