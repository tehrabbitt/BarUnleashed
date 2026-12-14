// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Pages;
using BarUnleashed.Core.Models;
using BarUnleashed.Simulator;

namespace BarUnleashed.App.Services;

/// <summary>Simulator hosting and scripted states for --sim and --demo (screenshots and manual testing).</summary>
public static class DemoScript
{
    public static async Task<SimulatorHost> StartSimulatorAsync(AppOptions options)
    {
        var sim = await SimulatorHost.StartAsync(new SimulatorOptions
        {
            Urls = "http://127.0.0.1:0",
            Scenario = SimulatorOptions.Scenarios.Contains(options.SimulatorScenario) ? options.SimulatorScenario : "default",
            RebootDuration = TimeSpan.FromSeconds(1),
        });
        if (options.Demo == "clock-off")
            lock (sim.State.Sync) sim.State.ClockOffsetMs = 7 * 60_000 + 20_000;
        return sim;
    }

    public static async Task RunAsync(AppServices s, string demo)
    {
        for (var i = 0; i < 200 && !s.Session.IsConnected; i++) await Task.Delay(50);
        if (!s.Session.IsConnected) return;
        await Task.Delay(400);
        var t = s.Timer;
        switch (demo)
        {
            case "paused":
                if (!t.IsActive) await t.StartSimpleAsync(TimeSpan.FromMinutes(25), new BusyBarSettings { Theme = "coding" });
                await Task.Delay(1200);
                await t.PauseAsync();
                break;
            case "interval":
                await t.StartIntervalAsync(TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), 4, true));
                break;
            case "infinite":
                await t.StartInfiniteAsync(new BusyBarSettings { Theme = "on_air" });
                break;
            case "phase-end":
                await t.SendRawAsync(c =>
                {
                    var d = c.StartInterval(TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), 4, false));
                    d.Snapshot.CurrentIntervalTimeLeftMs = 1500;
                    return d;
                });
                break;
            case "done":
                await t.SendRawAsync(c => c.StartSimple(TimeSpan.FromSeconds(1.5)));
                break;
            case "profile-sheet":
                s.Navigation.Navigate(PageIds.Timer);
                await Task.Delay(300);
                if (s.Navigation.Current?.ViewModel is Pages.Timer.TimerPageViewModel vm)
                    _ = vm.EditProfileCommand.ExecuteAsync(vm.Busy);
                break;
            case "notices":
                s.Navigation.Navigate(PageIds.About);
                await Task.Delay(300);
                if (s.Navigation.Current?.ViewModel is Pages.About.AboutPageViewModel about)
                    _ = about.ShowNoticesCommand.ExecuteAsync(null);
                break;
            case "toast":
                s.Dialogs.ShowToast(Strings.ClockSetDone, ToastKind.Success, duration: TimeSpan.FromSeconds(30));
                s.Dialogs.ShowToast(Strings.TimerNotConfirmed, ToastKind.Warning, Strings.BannerClockAction, () => { }, TimeSpan.FromSeconds(30));
                break;
            case "unplug" or "replug":
                await Task.Delay(600);
                if (Program.Simulator is { } host)
                {
                    var url = host.Url;
                    await host.DisposeAsync();
                    Program.Simulator = null;
                    if (demo == "replug")
                    {
                        await Task.Delay(2500);
                        Program.Simulator = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = url, RebootDuration = TimeSpan.FromSeconds(1) });
                    }
                }
                break;
            case "confirm":
                _ = s.Dialogs.ConfirmAsync(Strings.TimerStop, Strings.TimerStopConfirm, Strings.TimerStop, destructive: true);
                break;
        }
    }
}
