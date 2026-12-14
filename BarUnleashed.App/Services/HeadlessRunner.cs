// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using BarUnleashed.App.Pages;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Services;

/// <summary>
/// --screenshot: runs the real shell on the Avalonia headless platform with Skia rendering, waits until the page
/// reports ready and live data arrived, saves a PNG and exits.
/// </summary>
public static class HeadlessRunner
{
    public static int Run(AppOptions options, UsbProbeOptions? usb)
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();
        if (SynchronizationContext.Current is null)
            SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());

        var services = AppServices.Create(options, usb);
        App.InstallErrorHandlers(services);
        var window = App.CreateMainWindow(services);
        window.Width = options.Width ?? 1280;
        window.Height = options.Height ?? 800;
        App.HeadlessWindow = window;
        window.Show();
        App.StartSession(services);

        var sw = Stopwatch.StartNew();
        var readyAt = TimeSpan.Zero;
        var expectDevice = options.Simulator && options.Demo is not ("waking" or "unplug");
        while (sw.Elapsed < TimeSpan.FromSeconds(25))
        {
            Pump();
            var page = services.Navigation.Current?.ViewModel;
            var ready = page is { IsReadyForScreenshot: true }
                && (!expectDevice || (services.Session.IsConnected && services.Session.FrontImage is not null));
            if (ready && readyAt == TimeSpan.Zero) readyAt = sw.Elapsed;
            if (!ready) readyAt = TimeSpan.Zero;
            if (options.Demo == "unplug" && services.Session.IsConnected) readyAt = TimeSpan.Zero;
            if (readyAt != TimeSpan.Zero && sw.Elapsed - readyAt > TimeSpan.FromSeconds(options.ScreenshotWaitSeconds)) break;
        }
        for (var i = 0; i < 10; i++) Pump();

        var frame = window.CaptureRenderedFrame();
        var path = Path.GetFullPath(options.Screenshot!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        frame?.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Console.WriteLine(frame is null ? "no frame rendered" : $"saved {path} (page {services.Navigation.CurrentId}, {sw.Elapsed.TotalSeconds:0.0} s)");
        Environment.Exit(frame is null ? 1 : 0);
        return 0;
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(16);
    }
}
