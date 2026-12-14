// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Modules;

/// <summary>
/// The single list of modules. To add one: reference its project from BarUnleashed.App.csproj and add one line,
/// for example <c>() =&gt; new BarUnleashed.Ble.BleModule(),</c>. Guard Windows-only modules with OperatingSystem.IsWindows().
/// </summary>
public static class ModuleCatalog
{
    public static IReadOnlyList<Func<IAppModule?>> All { get; } =
    [
        () => new Pages.Lan.LanModule(),
        () => new Bluetooth.BleModule(),
        () => new Automation.AutomationModule(),
    ];
}
