// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Media;
using BarUnleashed.App.Pages;
using BarUnleashed.App.Pages.Notifications;
using BarUnleashed.App.Pages.Presence;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Modules.Automation;

/// <summary>Local notification API, notification queue and call presence (BarUnleashed.Automation).</summary>
public sealed class AutomationModule : IAppModule
{
    private AutomationService? _automation;

    public string Id => "automation";

    public void Initialize(AppServices services)
    {
        var demoPresence = services.Options.Simulator && services.Options.Demo?.StartsWith("presence", StringComparison.Ordinal) == true;
        _automation = new AutomationService(services, environment: demoPresence ? DemoPresence.Create() : null);
        services.Add(_automation);
        RegisterIcons();
    }

    public IEnumerable<PageDescriptor> Pages => [NotificationsPage.Descriptor, PresencePage.Descriptor];

    public IEnumerable<TrayMenuItem> TrayItems
    {
        get
        {
            var a = _automation;
            if (a is null) return [];
            return
            [
                new TrayMenuItem(NotificationsStrings.TrayPause, () => _ = a.SetPausedAsync(true), 600) { IsEnabled = () => !a.IsPaused },
                new TrayMenuItem(NotificationsStrings.TrayResume, () => _ = a.SetPausedAsync(false), 601) { IsEnabled = () => a.IsPaused },
                new TrayMenuItem(PresenceStrings.TrayOn, () => _ = a.UpdateAsync(s => s.Presence.Enabled = true), 610) { IsEnabled = () => !a.PresenceEnabled },
                new TrayMenuItem(PresenceStrings.TrayOff, () => _ = a.UpdateAsync(s => s.Presence.Enabled = false), 611) { IsEnabled = () => a.PresenceEnabled },
            ];
        }
    }

    public Task StartAsync(CancellationToken ct) => _automation?.StartAsync(ct) ?? Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_automation is not null) await _automation.DisposeAsync();
    }

    private static void RegisterIcons()
    {
        if (Application.Current is not { } app) return;
        app.Resources[NotificationsPage.IconKey] = StreamGeometry.Parse(
            "M12 2a1.5 1.5 0 0 1 1.5 1.5v.66A6.5 6.5 0 0 1 18.5 10.5V15l2 2.6V19h-17v-1.4l2-2.6v-4.5a6.5 6.5 0 0 1 5-6.34V3.5A1.5 1.5 0 0 1 12 2Z"
            + "M12 6.1a4.5 4.5 0 0 0-4.5 4.4v5.2L6.6 17h10.8l-.9-1.3v-5.2A4.5 4.5 0 0 0 12 6.1ZM9.6 20.2h4.8a2.5 2.5 0 0 1-4.8 0Z");
        app.Resources[PresencePage.IconKey] = StreamGeometry.Parse(
            "M12 2a3.5 3.5 0 0 1 3.5 3.5v6a3.5 3.5 0 0 1-7 0v-6A3.5 3.5 0 0 1 12 2Zm0 2a1.5 1.5 0 0 0-1.5 1.5v6a1.5 1.5 0 0 0 3 0v-6A1.5 1.5 0 0 0 12 4Z"
            + "M5 11h2a5 5 0 0 0 10 0h2a7 7 0 0 1-6 6.93V20h3v2H8v-2h3v-2.07A7 7 0 0 1 5 11Z");
    }
}
