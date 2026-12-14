// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.TimerControl;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Server;

public sealed record NotificationApiServerOptions
{
    /// <summary>TCP port; 0 picks a free one (tests).</summary>
    public int Port { get; init; } = ServerSettings.DefaultPort;
    public bool AllowLan { get; init; }
    public bool RequireTokenOnLoopback { get; init; }
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];
    public HttpLimits Limits { get; init; } = new();
    public int RequestsPerMinute { get; init; } = 120;
    public bool EnableTimerEndpoints { get; init; }
    public int MaxConnections { get; init; } = 16;
    public string AppVersion { get; init; } = DefaultVersion();

    public static NotificationApiServerOptions FromSettings(ServerSettings s, string? appVersion = null) => new()
    {
        Port = s.Port,
        AllowLan = s.AllowLan,
        RequireTokenOnLoopback = s.RequireTokenOnLoopback,
        AllowedHosts = s.AllowedHosts.ToList(),
        AllowedOrigins = s.AllowedOrigins.ToList(),
        Limits = new HttpLimits { MaxBodyBytes = s.MaxBodyKb * 1024 },
        RequestsPerMinute = s.RequestsPerMinute,
        EnableTimerEndpoints = s.EnableTimerEndpoints,
        AppVersion = appVersion ?? DefaultVersion(),
    };

    private static string DefaultVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(NotificationApiServerOptions).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? asm.GetName().Version?.ToString() ?? "0";
        var plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }
}

/// <summary>
/// Local webhook API on a small TcpListener based HTTP/1.1 server: no admin rights, no URL ACL, no ASP.NET Core dependency.
/// Loopback only unless LAN access is enabled, in which case every request needs the bearer token.
/// </summary>
public sealed class NotificationApiServer : IAsyncDisposable
{
    private static readonly string[] HiddenHeaders = ["authorization", "cookie", "proxy-authorization"];

    private readonly NotificationApiServerOptions _o;
    private readonly NotificationPresenter _presenter;
    private readonly WebhookMapper _mapper;
    private readonly Func<string?> _tokenProvider;
    private readonly Func<CancellationToken, Task<ApiStatus>>? _statusProvider;
    private readonly IAutomationTimer? _timer;
    private readonly TokenBucket _rate;
    private readonly List<TcpListener> _listeners = [];
    private readonly SemaphoreSlim _connections;
    private CancellationTokenSource? _cts;
    private readonly List<Task> _acceptLoops = [];
    private long _requests;
    private long _rejected;

    public NotificationApiServer(NotificationApiServerOptions options, NotificationPresenter presenter, WebhookMapper mapper,
        Func<string?> tokenProvider, Func<CancellationToken, Task<ApiStatus>>? statusProvider = null, IAutomationTimer? timer = null,
        IClock? clock = null)
    {
        _o = options ?? throw new ArgumentNullException(nameof(options));
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _statusProvider = statusProvider;
        _timer = timer;
        _rate = new TokenBucket(Math.Max(1, options.RequestsPerMinute), TimeSpan.FromMinutes(1), clock ?? SystemClock.Instance);
        _connections = new SemaphoreSlim(Math.Max(1, options.MaxConnections));
    }

    public NotificationApiServerOptions Options => _o;
    public int Port { get; private set; }
    public bool IsRunning => _cts is not null;
    public long RequestCount => Interlocked.Read(ref _requests);
    public long RejectedCount => Interlocked.Read(ref _rejected);
    public string? LastError { get; private set; }

    /// <summary>Raised after each request with method, path and status (never the body or headers).</summary>
    public event EventHandler<(string Method, string Path, int Status)>? RequestHandled;

    public Task StartAsync()
    {
        if (_cts is not null) return Task.CompletedTask;
        try
        {
            if (_o.AllowLan)
            {
                TcpListener l;
                try
                {
                    l = new TcpListener(IPAddress.IPv6Any, _o.Port);
                    l.Server.DualMode = true;
                    l.Start();
                }
                catch (SocketException)
                {
                    l = new TcpListener(IPAddress.Any, _o.Port);
                    l.Start();
                }
                _listeners.Add(l);
            }
            else
            {
                var v4 = new TcpListener(IPAddress.Loopback, _o.Port);
                v4.Start();
                _listeners.Add(v4);
                var port = ((IPEndPoint)v4.LocalEndpoint).Port;
                try
                {
                    var v6 = new TcpListener(IPAddress.IPv6Loopback, port);
                    v6.Start();
                    _listeners.Add(v6);
                }
                catch (SocketException) { }
            }
        }
        catch (SocketException ex)
        {
            foreach (var l in _listeners) l.Stop();
            _listeners.Clear();
            LastError = $"Could not listen on port {_o.Port}: {ex.Message}";
            throw;
        }
        Port = ((IPEndPoint)_listeners[0].LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        foreach (var l in _listeners)
        {
            var listener = l;
            _acceptLoops.Add(Task.Run(() => AcceptLoopAsync(listener, _cts.Token)));
        }
        LastError = null;
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts is null) return;
        _cts.Cancel();
        foreach (var l in _listeners) l.Stop();
        try { await Task.WhenAll(_acceptLoops).ConfigureAwait(false); }
        catch (Exception) { }
        _listeners.Clear();
        _acceptLoops.Clear();
        _cts.Dispose();
        _cts = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { if (ct.IsCancellationRequested) return; continue; }
            _ = Task.Run(() => HandleConnectionAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        client.NoDelay = true;
        var remote = (IPEndPoint)client.Client.RemoteEndPoint!;
        var stream = client.GetStream();
        if (!await _connections.WaitAsync(0, ct).ConfigureAwait(false))
        {
            Interlocked.Increment(ref _rejected);
            try { await HttpWire.WriteResponseAsync(stream, Json(503, new ApiError("Too many connections.")), false, ct).ConfigureAwait(false); }
            catch (Exception) { }
            return;
        }
        try
        {
            HttpResponseData response;
            var method = "?";
            var path = "?";
            var headOnly = false;
            try
            {
                if (!_o.AllowLan && !ApiSecurity.IsLoopback(remote.Address))
                    throw new HttpWireException(403, "Only local connections are accepted.");
                var request = await HttpWire.ReadRequestAsync(stream, remote, _o.Limits, ct).ConfigureAwait(false);
                method = request.Method;
                path = request.Path;
                headOnly = method == "HEAD";
                response = await HandleAsync(request, ct).ConfigureAwait(false);
            }
            catch (HttpWireException ex)
            {
                response = Json(ex.Status, new ApiError(ex.Message));
            }
            Interlocked.Increment(ref _requests);
            await HttpWire.WriteResponseAsync(stream, response, headOnly, ct).ConfigureAwait(false);
            RequestHandled?.Invoke(this, (method, path, response.Status));
            await LingerAsync(client, stream, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            _connections.Release();
        }
    }

    private static async Task LingerAsync(TcpClient client, NetworkStream stream, CancellationToken ct)
    {
        client.Client.Shutdown(SocketShutdown.Send);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(500));
        var buf = new byte[4096];
        var total = 0;
        try
        {
            while (total < 64 * 1024)
            {
                var n = await stream.ReadAsync(buf, cts.Token).ConfigureAwait(false);
                if (n == 0) break;
                total += n;
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Applies every check and routes the request. Socket free, used directly by tests.</summary>
    public async Task<HttpResponseData> HandleAsync(HttpRequestData req, CancellationToken ct = default)
    {
        var loopback = ApiSecurity.IsLoopback(req.Remote.Address);
        if (!_o.AllowLan && !loopback) return Json(403, new ApiError("Only local connections are accepted."));
        if (!_rate.TryTake())
        {
            var r = Json(429, new ApiError("Too many requests."));
            r.Headers["Retry-After"] = "5";
            return r;
        }
        if (!ApiSecurity.IsAllowedHost(req.Header("host"), _o.AllowLan, _o.AllowedHosts))
            return Json(403, new ApiError("Host header not allowed."));
        if (string.Equals(req.Header("sec-fetch-site"), "cross-site", StringComparison.OrdinalIgnoreCase) && req.Header("origin") is null)
            return Json(403, new ApiError("Cross-site requests are not allowed."));

        var origin = req.Header("origin");
        string? corsOrigin = null;
        if (origin is not null)
        {
            if (!_o.AllowedOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase)))
                return Json(403, new ApiError("Cross-origin requests are not allowed."));
            corsOrigin = origin;
        }
        if (req.Method == "OPTIONS")
        {
            if (corsOrigin is null) return Json(405, new ApiError("Method not allowed."));
            var pre = new HttpResponseData(204, "text/plain", []);
            AddCors(pre, corsOrigin);
            pre.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE";
            pre.Headers["Access-Control-Allow-Headers"] = "Authorization, Content-Type";
            pre.Headers["Access-Control-Max-Age"] = "600";
            return pre;
        }

        var tokenRequired = _o.AllowLan || _o.RequireTokenOnLoopback || !loopback;
        var publicHelp = loopback && req.Method is "GET" or "HEAD" && req.Path == "/";
        if (tokenRequired && !publicHelp)
        {
            var expected = _tokenProvider();
            if (string.IsNullOrEmpty(expected))
                return Json(503, new ApiError("No API token is configured; set one in BarUnleashed."));
            if (!ApiSecurity.TokenMatches(ApiSecurity.BearerToken(req.Header("authorization")), expected))
            {
                var unauthorized = Json(401, new ApiError("Missing or wrong bearer token."));
                unauthorized.Headers["WWW-Authenticate"] = "Bearer realm=\"BarUnleashed\"";
                return unauthorized;
            }
        }

        HttpResponseData response;
        try { response = await RouteAsync(req, ct).ConfigureAwait(false); }
        catch (JsonException ex) { response = Json(400, new ApiError("Invalid JSON.", [ex.Message])); }
        if (corsOrigin is not null) AddCors(response, corsOrigin);
        return response;
    }

    private static void AddCors(HttpResponseData r, string origin)
    {
        r.Headers["Access-Control-Allow-Origin"] = origin;
        r.Headers["Vary"] = "Origin";
    }

    private async Task<HttpResponseData> RouteAsync(HttpRequestData req, CancellationToken ct)
    {
        var path = req.Path.Length > 1 ? req.Path.TrimEnd('/') : req.Path;
        var get = req.Method is "GET" or "HEAD";
        switch (path)
        {
            case "/":
                return get ? HttpResponseData.Text(200, ApiDocs.HelpPage(Port, _o), "text/html; charset=utf-8").WithCsp() : NotAllowed("GET");
            case "/v1/openapi.json":
                return get ? new HttpResponseData(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(ApiDocs.OpenApiJson(_o))) : NotAllowed("GET");
            case "/v1/status":
                return get ? await StatusAsync(ct).ConfigureAwait(false) : NotAllowed("GET");
            case "/v1/queue":
                return get ? Json(200, new ApiQueueResponse(_presenter.GetQueue(), _presenter.GetStatus())) : NotAllowed("GET");
            case "/v1/clear":
                return req.Method == "POST" ? Json(200, new ApiCountResponse(_presenter.Clear())) : NotAllowed("POST");
            case "/v1/notify":
                return req.Method == "POST" ? Notify(req) : NotAllowed("POST");
        }
        if (path.StartsWith("/v1/notify/", StringComparison.Ordinal))
        {
            if (req.Method != "DELETE") return NotAllowed("DELETE");
            var id = path["/v1/notify/".Length..];
            if (!BarNotification.IsValidId(id)) return Json(400, new ApiError("Invalid id."));
            return _presenter.Dismiss(id) ? Json(200, new ApiNotifyResponse(id, "dismissed")) : Json(404, new ApiError("No notification with that id."));
        }
        if (path.StartsWith("/v1/hooks/", StringComparison.Ordinal))
        {
            if (req.Method != "POST") return NotAllowed("POST");
            return Hook(req, path["/v1/hooks/".Length..]);
        }
        if (path.StartsWith("/v1/timer/", StringComparison.Ordinal))
        {
            if (req.Method != "POST") return NotAllowed("POST");
            if (!_o.EnableTimerEndpoints || _timer is null) return Json(404, new ApiError("Timer endpoints are disabled in the settings."));
            return await TimerAsync(req, path["/v1/timer/".Length..], ct).ConfigureAwait(false);
        }
        return Json(404, new ApiError("Not found. See GET / for the endpoint list."));
    }

    private static HttpResponseData? RequireJson(HttpRequestData req, bool bodyRequired)
    {
        if (req.Body.Length == 0) return bodyRequired ? Json(400, new ApiError("A JSON body is required.")) : null;
        var ct = req.Header("content-type");
        var mediaType = ct?.Split(';')[0].Trim();
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) &&
            !(mediaType?.EndsWith("+json", StringComparison.OrdinalIgnoreCase) ?? false))
            return Json(415, new ApiError("Content-Type must be application/json."));
        return null;
    }

    private HttpResponseData Notify(HttpRequestData req)
    {
        if (RequireJson(req, true) is { } bad) return bad;
        var n = JsonSerializer.Deserialize(req.Body, AutomationJsonContext.Default.BarNotification);
        if (n is null) return Json(400, new ApiError("A JSON object is required."));
        return EnqueueResponse(_presenter.Enqueue(n));
    }

    private static HttpResponseData EnqueueResponse(EnqueueResult r) => r.Status switch
    {
        EnqueueStatus.Queued => Json(202, new ApiNotifyResponse(r.Id!, "queued")),
        EnqueueStatus.Replaced => Json(202, new ApiNotifyResponse(r.Id!, "replaced")),
        EnqueueStatus.Invalid => Json(422, new ApiError("Invalid notification.", r.Errors)),
        EnqueueStatus.RateLimited => WithRetry(Json(429, new ApiError("Too many notifications.", r.Errors))),
        EnqueueStatus.QueueFull => WithRetry(Json(503, new ApiError("The queue is full.", r.Errors))),
        _ => Json(409, new ApiError("Dropped.", r.Errors)),
    };

    private static HttpResponseData WithRetry(HttpResponseData r)
    {
        r.Headers["Retry-After"] = "10";
        return r;
    }

    private HttpResponseData Hook(HttpRequestData req, string name)
    {
        if (!WebhookMapper.IsValidName(name)) return Json(400, new ApiError("Invalid hook name."));
        if (RequireJson(req, true) is { } bad) return bad;
        var payload = JsonNode.Parse(req.Body, documentOptions: new JsonDocumentOptions { MaxDepth = 32, AllowTrailingCommas = true });
        var headers = req.Headers.Where(h => !HiddenHeaders.Contains(h.Key)).ToDictionary(h => h.Key, h => h.Value);
        var result = _mapper.Map(name, payload, headers);
        switch (result.Outcome)
        {
            case WebhookOutcome.Skip:
                return Json(200, new ApiHookResponse(result.Adapter, "skipped", null));
            case WebhookOutcome.Dismiss:
                var found = _presenter.Dismiss(result.DismissId!);
                return Json(200, new ApiHookResponse(result.Adapter, found ? "dismissed" : "not_found", result.DismissId));
            case WebhookOutcome.Unmapped:
                return Json(422, new ApiHookResponse(result.Adapter, "unmapped", null, [result.Error ?? "Payload not understood."]));
        }
        var r = _presenter.Enqueue(result.Notification!);
        return r.Accepted
            ? Json(202, new ApiHookResponse(result.Adapter, r.Status == EnqueueStatus.Replaced ? "replaced" : "queued", r.Id))
            : EnqueueResponse(r);
    }

    private async Task<HttpResponseData> TimerAsync(HttpRequestData req, string actionName, CancellationToken ct)
    {
        TimerAction? action = actionName switch
        {
            "start" => TimerAction.Start,
            "pause" => TimerAction.Pause,
            "resume" => TimerAction.Resume,
            "stop" => TimerAction.Stop,
            _ => null,
        };
        if (action is null) return Json(404, new ApiError("Unknown timer action; use start, pause, resume or stop."));
        if (RequireJson(req, false) is { } bad) return bad;
        TimerStartOptions? start = null;
        if (action == TimerAction.Start)
        {
            var body = req.Body.Length > 0 ? JsonSerializer.Deserialize(req.Body, AutomationJsonContext.Default.ApiTimerRequest) : null;
            if (body?.Minutes is < 5 or > 24 * 60) return Json(422, new ApiError("minutes must be 5..1440."));
            start = new TimerStartOptions
            {
                Duration = body?.Minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                Profile = string.Equals(body?.Profile, "custom", StringComparison.OrdinalIgnoreCase) ? ProfileSlot.Custom : ProfileSlot.Busy,
            };
        }
        try
        {
            var ok = await _timer!.RunAsync(action.Value, start, ct).ConfigureAwait(false);
            var state = await _timer.GetStateAsync(ct).ConfigureAwait(false);
            if (state is null) return Json(503, new ApiError("No bar is connected."));
            return Json(200, new ApiTimerResponse(actionName, ok, state));
        }
        catch (Exception ex) when (ex is Core.Api.BusyBarApiException or Core.Api.BusyBarConnectionException or Core.Api.BusyBarTimeoutException
                                       or Core.Timer.TimerTimestampException)
        {
            return Json(502, new ApiError("The bar did not accept the timer command.", [ex.Message]));
        }
    }

    private async Task<HttpResponseData> StatusAsync(CancellationToken ct)
    {
        ApiStatus status;
        if (_statusProvider is not null)
        {
            try { status = await _statusProvider(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { status = new ApiStatus { Presenter = _presenter.GetStatus() }; LastError = ex.Message; }
        }
        else status = new ApiStatus { Connected = _presenter.GetStatus().Connected, Presenter = _presenter.GetStatus() };
        status = status with { Version = _o.AppVersion, TimerEndpoints = _o.EnableTimerEndpoints && _timer is not null };
        return Json(200, status);
    }

    private static HttpResponseData NotAllowed(string allow)
    {
        var r = Json(405, new ApiError("Method not allowed."));
        r.Headers["Allow"] = allow;
        return r;
    }

    internal static HttpResponseData Json<T>(int status, T value)
    {
        var typeInfo = (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)AutomationJsonContext.Default.GetTypeInfo(typeof(T))!;
        return new HttpResponseData(status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, typeInfo));
    }
}

internal static class HttpResponseExtensions
{
    public static HttpResponseData WithCsp(this HttpResponseData r)
    {
        r.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
        r.Headers["X-Frame-Options"] = "DENY";
        return r;
    }
}
