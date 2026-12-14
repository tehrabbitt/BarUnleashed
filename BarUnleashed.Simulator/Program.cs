// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Simulator;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        SimulatorOptions options;
        try
        {
            options = SimulatorOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            Console.Error.WriteLine(SimulatorOptions.Usage);
            return 2;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(SimulatorOptions.Usage);
            return 0;
        }

        if (options.SelfTest)
            return await SelfTest.RunAsync(options);

        await using var host = await SimulatorHost.StartAsync(options);
        Console.WriteLine($"BUSY Bar simulator listening on {host.Url} (scenario {options.Scenario}, API {host.State.ApiVersion}, transport {host.State.Transport}, access {host.State.AccessMode})");
        Console.WriteLine("Press Ctrl+C to stop.");
        var done = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
        host.App.Lifetime.ApplicationStopping.Register(() => done.TrySetResult());
        await done.Task;
        return 0;
    }
}
