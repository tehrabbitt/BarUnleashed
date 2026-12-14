// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BarUnleashed.Link.Tests;

/// <summary>In-process Kestrel server on a loopback port that imitates the bar's HTTP and WebSocket surface.</summary>
internal sealed class FakeBar : IAsyncDisposable
{
    private readonly WebApplication _app;

    public delegate Task SessionHandler(WebSocket socket, int connectionIndex, HttpContext context);

    public ConcurrentQueue<string> ReceivedCommands { get; } = new();
    public ConcurrentQueue<string> Queries { get; } = new();
    public ConcurrentQueue<string> Requests { get; } = new();
    public int Connections => _connections;
    public string Serial { get; set; } = "TESTSERIAL0001";
    public string UsbMac { get; set; } = "02:00:00:00:00:01";
    public int? ForceStatus { get; set; }
    public SessionHandler Session { get; set; } = (_, _, _) => Task.CompletedTask;

    private int _connections;

    private FakeBar(WebApplication app) => _app = app;

    public Uri BaseUri { get; private set; } = null!;

    public static async Task<FakeBar> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var bar = new FakeBar(app);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.Zero });
        app.Use(async (ctx, next) =>
        {
            bar.Requests.Enqueue(ctx.Request.Path + " token=" + (ctx.Request.Headers["X-API-Token"].FirstOrDefault() ?? "-"));
            if (bar.ForceStatus is int code && ctx.Request.Path != "/api/version")
            {
                ctx.Response.StatusCode = code;
                await ctx.Response.WriteAsync("{\"error\":\"Forbidden\"}");
                return;
            }
            await next();
        });
        app.MapGet("/api/version", () => Results.Text("{\"api_semver\":\"29.1.0\"}", "application/json"));
        app.MapGet("/api/status/device", () => Results.Text(
            $"{{\"serial_number\":\"{bar.Serial}\",\"usb_mac\":\"{bar.UsbMac}\",\"otp_valid\":true,\"otp_model\":\"BB.1\"}}", "application/json"));
        app.MapGet("/api/name", () => Results.Text("{\"name\":\"Test Bar\"}", "application/json"));
        app.Map("/api/status/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }
            bar.Queries.Enqueue(ctx.Request.QueryString.Value ?? string.Empty);
            var index = Interlocked.Increment(ref bar._connections);
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await bar.Session(ws, index, ctx);
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        bar.BaseUri = new Uri(address);
        return bar;
    }

    public async Task<string?> ReadCommandAsync(WebSocket ws, CancellationToken ct)
    {
        var buf = new byte[4096];
        var r = await ws.ReceiveAsync(buf, ct);
        if (r.MessageType == WebSocketMessageType.Close) return null;
        var text = Encoding.UTF8.GetString(buf, 0, r.Count);
        ReceivedCommands.Enqueue(text);
        return text;
    }

    public static Task SendAsync(WebSocket ws, Google.Protobuf.IMessage message, CancellationToken ct = default) =>
        ws.SendAsync(Google.Protobuf.MessageExtensions.ToByteArray(message), WebSocketMessageType.Binary, true, ct);

    public static async Task DrainUntilClosedAsync(WebSocket ws, CancellationToken ct)
    {
        var buf = new byte[1024];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await _app.StopAsync(cts.Token); } catch { }
        await _app.DisposeAsync();
    }
}
