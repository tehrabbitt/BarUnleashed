// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using BarUnleashed.App.Services;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Simulator;

namespace BarUnleashed.App;

internal static class Program
{
    internal static AppOptions Options { get; private set; } = new();
    internal static UsbProbeOptions? UsbOverride { get; private set; }
    internal static SingleInstance? Single { get; private set; }
    internal static SimulatorHost? Simulator { get; set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(AppOptions.Usage);
            return 0;
        }
        Options = AppOptions.Parse(args);

        SimulatorHost? sim = null;
        if (Options.Demo == "waking")
            UsbOverride = new UsbProbeOptions { DeviceAddress = System.Net.IPAddress.Loopback, Port = 9, RequireAdapter = false };
        else if (Options.Simulator)
        {
            sim = DemoScript.StartSimulatorAsync(Options).GetAwaiter().GetResult();
            Simulator = sim;
            UsbOverride = DeviceSession.SimulatorProbe(new Uri(sim.Url));
        }

        try
        {
            if (Options.IsHeadless) return HeadlessRunner.Run(Options, UsbOverride);

            if (!Options.AllowMultipleInstances && !Options.Simulator)
            {
                Single = SingleInstance.TryAcquire();
                if (Single is null) return 0;
            }
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Single?.Dispose();
            Simulator?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
