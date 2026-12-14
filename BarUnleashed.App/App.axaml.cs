// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BarUnleashed.App.Pages;
using BarUnleashed.App.Pages.Connect;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;

namespace BarUnleashed.App;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _window;
    private bool _trayHintShown;
    private bool _quitting;

    internal static Window? HeadlessWindow { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var options = Program.Options;
            var services = AppServices.Create(options, Program.UsbOverride);
            InstallErrorHandlers(services);
            _window = CreateMainWindow(services);
            desktop.MainWindow = _window;

            if (!options.IsHeadless)
            {
                services.Tray = new TrayService(services, ShowWindow, () => _ = QuitAsync(services));
                _window.HideRequested += (_, _) => HideToTray(services);
            }

            var startHidden = (options.StartMinimized || services.Settings.StartMinimized) && services.Tray is not null;
            if (!startHidden) _window.Show();

            if (Program.Single is { } single)
            {
                single.ShowRequested += (_, _) => Dispatcher.UIThread.Post(ShowWindow);
                single.Listen();
            }

            StartSession(services);
            desktop.ShutdownRequested += (_, _) => { if (!_quitting) _ = QuitAsync(services); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Last line of defence: an exception that escapes a handler becomes a toast instead of a crash.</summary>
    public static void InstallErrorHandlers(AppServices services)
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            services.Dialogs.ShowError(e.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
    }

    /// <summary>Builds the main window for a composed set of services (also used by the headless screenshot runner).</summary>
    public static MainWindow CreateMainWindow(AppServices services)
    {
        var window = new MainWindow { DataContext = new ShellViewModel(services) };
        if (services.Options.Width is { } w) window.Width = w;
        if (services.Options.Height is { } h) window.Height = h;
        return window;
    }

    /// <summary>Starts discovery, shows the first page and runs the demo script when requested.</summary>
    public static void StartSession(AppServices services)
    {
        var o = services.Options;
        services.Session.Start();
        if (o.Screen is { } screen) services.Navigation.Navigate(screen);
        else services.Navigation.Navigate(PageIds.Connect, ConnectPage.AutoContinue);
        _ = services.StartModulesAsync(CancellationToken.None);
        if (o.Simulator && o.Demo is { } demo) _ = DemoScript.RunAsync(services, demo);
    }

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void HideToTray(AppServices services)
    {
        if (_window is null) return;
        if (!services.Settings.MinimizeToTray || services.Tray is null)
        {
            _ = QuitAsync(services);
            return;
        }
        _window.Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            services.Dialogs.ShowToast(Strings.TrayStillRunning);
        }
    }

    private async Task QuitAsync(AppServices services)
    {
        if (_quitting) return;
        _quitting = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await services.DisposeAsync().AsTask().WaitAsync(cts.Token);
        }
        catch (Exception) { /* leaving anyway */ }
        if (_window is not null) _window.AllowClose = true;
        _desktop?.Shutdown();
    }
}
