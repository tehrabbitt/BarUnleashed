// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Server;
using BarUnleashed.Automation.TimerControl;

namespace BarUnleashed.Automation.Tests;

public class ServerTests
{
    private const string Token = "test-token-not-a-secret";
    private static readonly IPEndPoint Local = new(IPAddress.Loopback, 50000);
    private static readonly IPEndPoint Lan = new(IPAddress.Parse("192.0.2.77"), 50000);

    private sealed class FakeTimer : IAutomationTimer
    {
        public List<TimerAction> Actions { get; } = [];
        public TimerStartOptions? LastStart { get; private set; }
        public Task<TimerState?> GetStateAsync(CancellationToken ct) => Task.FromResult<TimerState?>(new TimerState(Actions.Count > 0, false, "Simple", "25:00", "Work"));
        public Task<bool> RunAsync(TimerAction action, TimerStartOptions? start, CancellationToken ct)
        {
            Actions.Add(action);
            LastStart = start;
            return Task.FromResult(true);
        }
    }

    private static (NotificationApiServer S, NotificationPresenter P, FakeTimer T) Create(NotificationApiServerOptions? o = null, string? token = Token)
    {
        var bar = new FakeBar();
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MaxPerMinute = 1000 });
        var t = new FakeTimer();
        var s = new NotificationApiServer(o ?? new NotificationApiServerOptions { Port = 0 }, p, new WebhookMapper(), () => token, timer: t);
        return (s, p, t);
    }

    private static HttpRequestData Req(string method, string path, string? body = null, IPEndPoint? remote = null,
        string host = "127.0.0.1:8737", string? contentType = "application/json", params (string, string)[] headers)
    {
        var h = new Dictionary<string, string> { ["host"] = host };
        if (body is not null && contentType is not null) h["content-type"] = contentType;
        foreach (var (k, v) in headers) h[k.ToLowerInvariant()] = v;
        return new HttpRequestData
        {
            Method = method, Path = path, Headers = h, Remote = remote ?? Local,
            Body = body is null ? [] : Encoding.UTF8.GetBytes(body),
        };
    }

    private static JsonNode Body(HttpResponseData r) => JsonNode.Parse(r.Body)!;

    [Fact]
    public async Task Loopback_without_token_is_allowed_by_default()
    {
        var (s, p, _) = Create();
        var r = await s.HandleAsync(Req("POST", "/v1/notify", """{"text":"hi","id":"a1"}"""));
        Assert.Equal(202, r.Status);
        Assert.Equal("a1", Body(r)["id"]!.GetValue<string>());
        Assert.True(p.Contains("a1"));
    }

    [Fact]
    public async Task Token_required_on_loopback_when_configured()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, RequireTokenOnLoopback = true });
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/v1/queue"))).Status);
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Authorization", "Bearer wrong")))).Status);
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Authorization", Token)))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Authorization", "Bearer " + Token)))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("GET", "/"))).Status);
        Assert.Equal("Bearer realm=\"BarUnleashed\"", (await s.HandleAsync(Req("GET", "/v1/queue"))).Headers["WWW-Authenticate"]);
    }

    [Fact]
    public async Task Lan_mode_requires_token_for_every_request()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, AllowLan = true });
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/v1/status", remote: Lan, host: "192.0.2.5:8737"))).Status);
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/v1/status"))).Status);
        Assert.Equal(401, (await s.HandleAsync(Req("GET", "/", remote: Lan, host: "192.0.2.5:8737"))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("GET", "/v1/status", remote: Lan, host: "192.0.2.5:8737", headers: ("Authorization", "Bearer " + Token)))).Status);
    }

    [Fact]
    public async Task Lan_mode_without_configured_token_refuses()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, AllowLan = true }, token: null);
        Assert.Equal(503, (await s.HandleAsync(Req("GET", "/v1/status", remote: Lan, host: "192.0.2.5"))).Status);
    }

    [Fact]
    public async Task Remote_peer_is_refused_in_loopback_mode()
    {
        var (s, _, _) = Create();
        Assert.Equal(403, (await s.HandleAsync(Req("GET", "/v1/status", remote: Lan, headers: ("Authorization", "Bearer " + Token)))).Status);
    }

    [Theory]
    [InlineData("evil.example", false, 403)]
    [InlineData("evil.example:8737", false, 403)]
    [InlineData("localhost:8737", false, 200)]
    [InlineData("[::1]:8737", false, 200)]
    [InlineData("127.0.0.1", false, 200)]
    [InlineData("192.0.2.5:8737", false, 403)]
    [InlineData("", false, 403)]
    [InlineData("localhost:80:80", false, 403)]
    public async Task Host_header_blocks_dns_rebinding(string host, bool lan, int expected)
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, AllowLan = lan });
        var r = await s.HandleAsync(Req("GET", "/v1/queue", host: host));
        Assert.Equal(expected, r.Status);
    }

    [Fact]
    public void Host_rules_in_lan_mode()
    {
        Assert.True(ApiSecurity.IsAllowedHost("192.0.2.5:8737", true, []));
        Assert.True(ApiSecurity.IsAllowedHost("[2001:db8::1]:8737", true, []));
        Assert.False(ApiSecurity.IsAllowedHost("bar.example", true, []));
        Assert.True(ApiSecurity.IsAllowedHost("bar.example:8737", true, ["bar.example"]));
        Assert.True(ApiSecurity.IsAllowedHost(Environment.MachineName + ":8737", true, []));
        Assert.False(ApiSecurity.IsAllowedHost(Environment.MachineName, false, []));
    }

    [Fact]
    public async Task Cors_is_closed_by_default()
    {
        var (s, p, _) = Create();
        var r = await s.HandleAsync(Req("POST", "/v1/notify", """{"text":"x"}""", headers: ("Origin", "https://evil.example")));
        Assert.Equal(403, r.Status);
        Assert.Empty(p.GetQueue());
        Assert.Equal(403, (await s.HandleAsync(Req("OPTIONS", "/v1/notify", headers: ("Origin", "https://evil.example")))).Status);
        Assert.Equal(403, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Origin", "null")))).Status);
        Assert.False((await s.HandleAsync(Req("GET", "/v1/queue"))).Headers.ContainsKey("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Allowed_origin_gets_cors_headers_and_preflight()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, AllowedOrigins = ["http://localhost:3000/"] });
        var pre = await s.HandleAsync(Req("OPTIONS", "/v1/notify", headers: ("Origin", "http://localhost:3000")));
        Assert.Equal(204, pre.Status);
        Assert.Equal("http://localhost:3000", pre.Headers["Access-Control-Allow-Origin"]);
        Assert.Contains("Authorization", pre.Headers["Access-Control-Allow-Headers"]);
        var r = await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Origin", "http://localhost:3000")));
        Assert.Equal(200, r.Status);
        Assert.Equal("Origin", r.Headers["Vary"]);
    }

    [Fact]
    public async Task Cross_site_fetch_metadata_is_refused()
    {
        var (s, _, _) = Create();
        Assert.Equal(403, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Sec-Fetch-Site", "cross-site")))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("GET", "/v1/queue", headers: ("Sec-Fetch-Site", "none")))).Status);
    }

    [Fact]
    public async Task Json_only()
    {
        var (s, _, _) = Create();
        Assert.Equal(415, (await s.HandleAsync(Req("POST", "/v1/notify", "text=hi", contentType: "application/x-www-form-urlencoded"))).Status);
        Assert.Equal(415, (await s.HandleAsync(Req("POST", "/v1/notify", "{\"text\":\"x\"}", contentType: "text/plain"))).Status);
        Assert.Equal(400, (await s.HandleAsync(Req("POST", "/v1/notify", "{not json"))).Status);
        Assert.Equal(400, (await s.HandleAsync(Req("POST", "/v1/notify"))).Status);
        Assert.Equal(202, (await s.HandleAsync(Req("POST", "/v1/notify", "{\"text\":\"x\"}", contentType: "application/json; charset=utf-8"))).Status);
    }

    [Fact]
    public async Task Request_rate_limit()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, RequestsPerMinute = 2 });
        await s.HandleAsync(Req("GET", "/v1/queue"));
        await s.HandleAsync(Req("GET", "/v1/queue"));
        var r = await s.HandleAsync(Req("GET", "/v1/queue"));
        Assert.Equal(429, r.Status);
        Assert.True(r.Headers.ContainsKey("Retry-After"));
    }

    [Fact]
    public async Task Notify_validation_errors_are_422_with_details()
    {
        var (s, _, _) = Create();
        var r = await s.HandleAsync(Req("POST", "/v1/notify", """{"text":"x","icon":"unicorn","priority":500}"""));
        Assert.Equal(422, r.Status);
        Assert.Equal(2, Body(r)["details"]!.AsArray().Count);
    }

    [Fact]
    public async Task Notify_accepts_every_documented_field()
    {
        var (s, p, _) = Create();
        var r = await s.HandleAsync(Req("POST", "/v1/notify", """
            {"id":"deploy","title":"Deploy","text":"prod done","icon":"check","color":"#00FF00","title_color":"orange",
             "background":"#101010","style":"scroll","font":"condensed","duration":20,"priority":70,"ttl":60,
             "sound":"volume_change","led":"green","back_text":"deployed v1.2","icon_color":"white"}
            """));
        Assert.Equal(202, r.Status);
        var q = p.GetQueue().Single();
        Assert.Equal("Deploy", q.Title);
        Assert.Equal(70, q.Priority);
    }

    [Fact]
    public async Task Delete_queue_clear_endpoints()
    {
        var (s, p, _) = Create();
        await s.HandleAsync(Req("POST", "/v1/notify", """{"text":"a","id":"one"}"""));
        await s.HandleAsync(Req("POST", "/v1/notify", """{"text":"b"}"""));
        var q = Body(await s.HandleAsync(Req("GET", "/v1/queue")));
        Assert.Equal(2, q["queue"]!.AsArray().Count);
        Assert.NotNull(q["presenter"]);
        Assert.Equal(200, (await s.HandleAsync(Req("DELETE", "/v1/notify/one"))).Status);
        Assert.Equal(404, (await s.HandleAsync(Req("DELETE", "/v1/notify/one"))).Status);
        Assert.Equal(400, (await s.HandleAsync(Req("DELETE", "/v1/notify/bad id"))).Status);
        var c = Body(await s.HandleAsync(Req("POST", "/v1/clear")));
        Assert.Equal(1, c["count"]!.GetValue<int>());
        Assert.Empty(p.GetQueue());
    }

    [Fact]
    public async Task Status_openapi_and_help()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, AppVersion = "9.9.9" });
        var st = Body(await s.HandleAsync(Req("GET", "/v1/status")));
        Assert.Equal("BarUnleashed", st["app"]!.GetValue<string>());
        Assert.Equal("9.9.9", st["version"]!.GetValue<string>());
        Assert.False(st["timer_endpoints"]!.GetValue<bool>());

        var oa = await s.HandleAsync(Req("GET", "/v1/openapi.json"));
        var doc = JsonNode.Parse(oa.Body)!;
        Assert.Equal("3.1.0", doc["openapi"]!.GetValue<string>());
        Assert.NotNull(doc["paths"]!["/v1/hooks/{name}"]);
        Assert.Contains("bell", doc["components"]!["schemas"]!["Notification"]!["properties"]!["icon"]!["enum"]!.ToJsonString());

        var help = await s.HandleAsync(Req("GET", "/"));
        Assert.StartsWith("text/html", help.ContentType);
        Assert.Contains("default-src 'none'", help.Headers["Content-Security-Policy"]);
        Assert.Contains("Not affiliated with", Encoding.UTF8.GetString(help.Body));
    }

    [Fact]
    public async Task Unknown_paths_and_methods()
    {
        var (s, _, _) = Create();
        Assert.Equal(404, (await s.HandleAsync(Req("GET", "/v2/thing"))).Status);
        var r = await s.HandleAsync(Req("GET", "/v1/notify"));
        Assert.Equal(405, r.Status);
        Assert.Equal("POST", r.Headers["Allow"]);
        Assert.Equal(405, (await s.HandleAsync(Req("POST", "/v1/queue"))).Status);
        Assert.Equal(405, (await s.HandleAsync(Req("GET", "/v1/hooks/github"))).Status);
    }

    [Fact]
    public async Task Timer_endpoints_are_off_by_default()
    {
        var (s, _, t) = Create();
        Assert.Equal(404, (await s.HandleAsync(Req("POST", "/v1/timer/start"))).Status);
        Assert.Empty(t.Actions);
    }

    [Fact]
    public async Task Timer_endpoints_when_enabled()
    {
        var (s, _, t) = Create(new NotificationApiServerOptions { Port = 0, EnableTimerEndpoints = true });
        var r = await s.HandleAsync(Req("POST", "/v1/timer/start", """{"minutes":25}"""));
        Assert.Equal(200, r.Status);
        Assert.Equal(TimeSpan.FromMinutes(25), t.LastStart!.Duration);
        Assert.True(Body(r)["confirmed"]!.GetValue<bool>());
        Assert.Equal(200, (await s.HandleAsync(Req("POST", "/v1/timer/pause"))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("POST", "/v1/timer/resume"))).Status);
        Assert.Equal(200, (await s.HandleAsync(Req("POST", "/v1/timer/stop"))).Status);
        Assert.Equal(404, (await s.HandleAsync(Req("POST", "/v1/timer/explode"))).Status);
        Assert.Equal(422, (await s.HandleAsync(Req("POST", "/v1/timer/start", """{"minutes":1}"""))).Status);
        Assert.Equal([TimerAction.Start, TimerAction.Pause, TimerAction.Resume, TimerAction.Stop], t.Actions);
    }

    [Fact]
    public void Token_comparison_and_generation()
    {
        Assert.True(ApiSecurity.TokenMatches("abc", "abc"));
        Assert.False(ApiSecurity.TokenMatches("abc", "abd"));
        Assert.False(ApiSecurity.TokenMatches("", "abc"));
        Assert.False(ApiSecurity.TokenMatches("abc", null));
        Assert.Equal("x y", ApiSecurity.BearerToken("bearer x y"));
        Assert.Null(ApiSecurity.BearerToken("Basic abc"));
        var a = ApiSecurity.GenerateToken();
        Assert.Equal(43, a.Length);
        Assert.NotEqual(a, ApiSecurity.GenerateToken());
        Assert.DoesNotContain('+', a);
    }

    private static async Task<(int Status, string Text)> RawAsync(int port, string request)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var stream = c.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        var status = int.Parse(text.Split(' ')[1]);
        return (status, text);
    }

    [Fact]
    public async Task Socket_level_limits_and_round_trip()
    {
        var (s, p, _) = Create(new NotificationApiServerOptions { Port = 0, Limits = new HttpLimits { MaxBodyBytes = 1024 } });
        await s.StartAsync();
        try
        {
            var body = """{"text":"over the wire"}""";
            var ok = await RawAsync(s.Port, $"POST /v1/notify HTTP/1.1\r\nHost: 127.0.0.1:{s.Port}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}");
            Assert.Equal(202, ok.Status);
            Assert.Contains("Connection: close", ok.Text);
            Assert.Contains("X-Content-Type-Options: nosniff", ok.Text);
            Assert.Single(p.GetQueue());

            var tooBig = await RawAsync(s.Port, $"POST /v1/notify HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/json\r\nContent-Length: 5000\r\n\r\n");
            Assert.Equal(413, tooBig.Status);

            var chunked = await RawAsync(s.Port, "POST /v1/notify HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n");
            Assert.Equal(501, chunked.Status);

            var dupHost = await RawAsync(s.Port, "GET /v1/queue HTTP/1.1\r\nHost: localhost\r\nHost: evil.example\r\n\r\n");
            Assert.Equal(400, dupHost.Status);

            var hugeHeader = await RawAsync(s.Port, "GET /v1/queue HTTP/1.1\r\nHost: localhost\r\nX-Pad: " + new string('a', 20000) + "\r\n\r\n");
            Assert.Equal(431, hugeHeader.Status);

            var traversal = await RawAsync(s.Port, "GET /v1/../secret HTTP/1.1\r\nHost: localhost\r\n\r\n");
            Assert.Equal(400, traversal.Status);

            var absolute = await RawAsync(s.Port, "GET http://evil.example/v1/queue HTTP/1.1\r\nHost: localhost\r\n\r\n");
            Assert.Equal(400, absolute.Status);

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{s.Port}/") };
            var status = await http.GetStringAsync("v1/status");
            Assert.Contains("\"app\":\"BarUnleashed\"", status);
        }
        finally { await s.StopAsync(); }
        Assert.False(s.IsRunning);
    }

    [Fact]
    public async Task Slow_header_times_out()
    {
        var (s, _, _) = Create(new NotificationApiServerOptions { Port = 0, Limits = new HttpLimits { HeaderTimeout = TimeSpan.FromMilliseconds(300) } });
        await s.StartAsync();
        try
        {
            var r = await RawAsync(s.Port, "GET /v1/queue HTTP/1.1\r\nHost: localhost\r\n");
            Assert.Equal(408, r.Status);
        }
        finally { await s.StopAsync(); }
    }
}
