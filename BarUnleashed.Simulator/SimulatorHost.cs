// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace BarUnleashed.Simulator;

/// <summary>Hosts the simulated device. Usable from Program and in-process from tests.</summary>
public sealed class SimulatorHost : IAsyncDisposable
{
    public WebApplication App { get; }
    public DeviceState State { get; }
    public StateStreamHub Hub { get; }
    public ApiRouter Router { get; }
    public SimulatorOptions Options { get; }
    public string Url { get; private set; } = "";

    SimulatorHost(WebApplication app, SimulatorOptions options)
    {
        App = app;
        Options = options;
        State = app.Services.GetRequiredService<DeviceState>();
        Hub = app.Services.GetRequiredService<StateStreamHub>();
        Router = app.Services.GetRequiredService<ApiRouter>();
    }

    /// <summary>Builds (but does not start) the web application from command line style arguments.</summary>
    public static WebApplication Build(string[] args) => Build(SimulatorOptions.Parse(args));

    public static WebApplication Build(SimulatorOptions options)
    {
        options.Validate();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Production",
        });
        builder.WebHost.UseUrls(options.Urls);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = null;
            k.AddServerHeader = false;
        });
        builder.Logging.ClearProviders();
        if (options.Verbose)
        {
            builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
            builder.Logging.SetMinimumLevel(LogLevel.Information);
        }

        var router = new ApiRouter();
        SystemEndpoints.Register(router);
        DisplayEndpoints.Register(router);
        StorageEndpoints.Register(router);
        TimerEndpoints.Register(router);
        NetworkEndpoints.Register(router);
        UpdateAccountEndpoints.Register(router);
        AppsEndpoints.Register(router);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(router);
        builder.Services.AddSingleton<DeviceState>();
        builder.Services.AddSingleton<StateStreamHub>();
        builder.Services.AddHostedService<DeviceTicker>();

        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        app.UseMiddleware<ApiMiddleware>();
        app.MapGet("/", () => Results.Content(LandingPage, "text/html"));
        return app;
    }

    public static async Task<SimulatorHost> StartAsync(SimulatorOptions options, CancellationToken ct = default)
    {
        var app = Build(options);
        var host = new SimulatorHost(app, options);
        await app.StartAsync(ct);
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        host.Url = addresses?.Addresses.FirstOrDefault()?.Replace("[::1]", "localhost") ?? options.Urls;
        return host;
    }

    public async Task StopAsync()
    {
        await App.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try { await App.StopAsync(); } catch (OperationCanceledException) { }
        await App.DisposeAsync();
    }

    const string LandingPage = """
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><title>BUSY Bar simulator</title></head>
        <body style="font-family:sans-serif;background:#111;color:#ddd">
        <h1>BUSY Bar simulator</h1>
        <p>Unofficial device simulator. The HTTP API lives under <code>/api</code>, the state stream at <code>/api/status/ws</code>.</p>
        </body></html>
        """;
}

internal sealed class DeviceTicker(DeviceState state) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            lock (state.Sync) state.Tick();
        }
    }
}
