// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Pages;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Modules;

/// <summary>An entry in the tray menu contributed by a module.</summary>
public sealed record TrayMenuItem(string Header, Action OnClick, int Order = 500)
{
    /// <summary>Evaluated each time the tray menu is refreshed; null means always enabled.</summary>
    public Func<bool>? IsEnabled { get; init; }
}

/// <summary>
/// Extension point for transports and background features (Bluetooth, Automation, ...).
/// Listed in <see cref="ModuleCatalog"/>. Lifetime: constructed, Initialize, pages and tray items read,
/// StartAsync after the main window exists, DisposeAsync on exit.
/// </summary>
public interface IAppModule : IAsyncDisposable
{
    string Id { get; }

    /// <summary>Called once on the UI thread after the core services exist and before any page is shown.</summary>
    void Initialize(AppServices services);

    /// <summary>Pages this module adds. A page with the id of a placeholder replaces it.</summary>
    IEnumerable<PageDescriptor> Pages => [];

    IEnumerable<TrayMenuItem> TrayItems => [];

    Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;
}
