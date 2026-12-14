// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json.Nodes;

namespace BarUnleashed.Simulator;

public sealed class Reply
{
    public int Status { get; init; } = 200;
    public byte[] Body { get; init; } = [];
    public string? ContentType { get; init; } = "application/json";
    public bool Close { get; init; }
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly byte[] OkBody = Encoding.UTF8.GetBytes("{\"result\":\"OK\"}\n");

    public static Reply Ok(int status = 200, bool close = false) => new() { Status = status, Body = OkBody, Close = close };

    public static Reply Json(JsonNode node, int status = 200, bool close = false) =>
        new() { Status = status, Body = Encoding.UTF8.GetBytes(node.ToJsonString()), Close = close };

    public static Reply Error(int status, string text, string? code = null, bool close = false)
    {
        var o = new JsonObject { ["error"] = text };
        if (code != null) o["error_code"] = code;
        return Json(o, status, close);
    }

    public static Reply BadRequest(string text = "Bad Request") => Error(400, text);

    public static Reply Raw(byte[] body, string contentType, int status = 200) =>
        new() { Status = status, Body = body, ContentType = contentType };
}

public sealed class ApiContext(HttpContext http, DeviceState state, Dictionary<string, string> routeValues)
{
    public HttpContext Http { get; } = http;
    public DeviceState State { get; } = state;
    public SimulatorOptions Options => State.Options;
    public Dictionary<string, string> RouteValues { get; } = routeValues;
    public ApiToken? AuthToken { get; set; }
    public bool ViaMintedToken => AuthToken != null;

    public string? Query(string name) => Http.Request.Query.TryGetValue(name, out var v) ? v.ToString() : null;
    public bool HasQuery(string name) => Http.Request.Query.ContainsKey(name);

    public async Task<JsonNode?> ReadJsonAsync(int limit = 256 * 1024)
    {
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = await Http.Request.Body.ReadAsync(buf, Http.RequestAborted)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > limit) return null;
        }
        return Json.TryParse(ms.ToArray());
    }

    public bool HasBody => Http.Request.ContentLength is long l ? l > 0 : Http.Request.Headers.TransferEncoding.Count > 0;

    /// <summary>Reads a raw upload with the firmware framing rules: Content-Length required, no chunked encoding, idle timeout.</summary>
    public async Task<(byte[]? data, Reply? error)> ReadUploadAsync(long limit, TimeSpan idle)
    {
        var req = Http.Request;
        if (req.Headers.TransferEncoding.Any(t => t != null && t.Contains("chunked", StringComparison.OrdinalIgnoreCase)))
            return (null, Reply.Error(400, "Bad Request", close: true));
        if (req.ContentLength is not long length)
            return (null, Reply.Error(400, "Bad Request", close: true));
        if (length > limit)
            return (null, Reply.Error(413, "Payload Too Large", close: true));
        var data = new byte[length];
        int read = 0;
        while (read < length)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Http.RequestAborted);
            cts.CancelAfter(idle);
            int n;
            try
            {
                n = await req.Body.ReadAsync(data.AsMemory(read, (int)Math.Min(64 * 1024, length - read)), cts.Token);
            }
            catch (OperationCanceledException) when (!Http.RequestAborted.IsCancellationRequested)
            {
                return (null, Reply.Error(408, "Upload timeout", close: true));
            }
            catch (Exception ex) when (ex is IOException or BadHttpRequestException)
            {
                return (null, Reply.Error(400, "Bad Request", close: true));
            }
            if (n == 0) return (null, Reply.Error(400, "Bad Request", close: true));
            read += n;
        }
        return (data, null);
    }
}

public sealed record Route(string Method, string Template, string? MinApi, Func<ApiContext, Task<Reply>> Handler)
{
    public string[] Segments { get; } = Template.Trim('/').Split('/');

    public bool TryMatch(string[] path, out Dictionary<string, string> values)
    {
        values = new(StringComparer.Ordinal);
        if (path.Length != Segments.Length) return false;
        for (int i = 0; i < path.Length; i++)
        {
            string seg = Segments[i];
            if (seg.StartsWith('{') && seg.EndsWith('}'))
            {
                if (path[i].Length == 0) return false;
                values[seg[1..^1]] = path[i];
            }
            else if (!string.Equals(seg, path[i], StringComparison.Ordinal)) return false;
        }
        return true;
    }
}

public sealed class ApiRouter
{
    readonly List<Route> _routes = [];
    public IReadOnlyList<Route> Routes => _routes;

    public void Map(string method, string template, string? minApi, Func<ApiContext, Task<Reply>> handler) =>
        _routes.Add(new Route(method, template, minApi, handler));

    public void Map(string method, string template, string? minApi, Func<ApiContext, Reply> handler) =>
        _routes.Add(new Route(method, template, minApi, c => Task.FromResult(handler(c))));

    public List<(Route route, Dictionary<string, string> values)> Match(string path)
    {
        var parts = path.Trim('/').Split('/');
        var result = new List<(Route, Dictionary<string, string>)>();
        foreach (var r in _routes)
            if (r.TryMatch(parts, out var v)) result.Add((r, v));
        return result;
    }
}

public static class Auth
{
    public enum Decision { Allow, Deny }

    public static Decision Authorize(DeviceState s, string? token, out ApiToken? minted)
    {
        minted = null;
        if (token != null)
        {
            minted = s.Tokens.FirstOrDefault(t => FixedEquals(t.Token, token));
            if (minted != null) minted.LastUsedAt = s.NowMs;
        }
        bool usb = s.Transport == "usb";
        if (!usb && s.AccessMode == "disabled") return Decision.Deny;
        if (!usb && s.AccessMode == "enabled") return Decision.Allow;
        if (token != null)
        {
            if (s.AccessKey != null && FixedEquals(s.AccessKey, token)) return Decision.Allow;
            if (minted != null) return Decision.Allow;
            return Decision.Deny;
        }
        return usb ? Decision.Allow : Decision.Deny;
    }

    static bool FixedEquals(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

public sealed class ApiMiddleware(RequestDelegate next, ApiRouter router, DeviceState state, StateStreamHub hub)
{
    static readonly string[] AlwaysAllowed = ["GET /api/version", "GET /api/access", "GET /api/transport"];

    public async Task InvokeAsync(HttpContext http)
    {
        string path = http.Request.Path.Value ?? "";
        if (!(path == "/api" || path.StartsWith("/api/", StringComparison.Ordinal)))
        {
            await next(http);
            return;
        }

        var resp = http.Response;
        resp.Headers["Access-Control-Allow-Origin"] = "*";
        resp.Headers["Access-Control-Allow-Headers"] = "*";

        if (state.IsRebooting)
        {
            http.Abort();
            return;
        }

        string fullUri = Uri.UnescapeDataString(path + http.Request.QueryString.Value);
        if (fullUri.Contains(".."))
        {
            await Write(http, Reply.Error(403, "Forbidden", close: true));
            return;
        }

        string method = http.Request.Method.ToUpperInvariant();
        var matches = router.Match(path);

        if (method == "OPTIONS")
        {
            string allow = matches.Count > 0 ? string.Join(", ", matches.Select(m => m.route.Method).Distinct().Append("OPTIONS")) : "GET, POST, PUT, DELETE, OPTIONS";
            resp.Headers["Allow"] = allow;
            resp.Headers["Access-Control-Allow-Methods"] = allow;
            resp.StatusCode = 200;
            return;
        }

        bool isWs = path == "/api/status/ws";
        string key = method + " " + path;
        ApiToken? minted = null;
        if (!AlwaysAllowed.Contains(key))
        {
            string? token = http.Request.Headers["X-API-Token"].FirstOrDefault();
            if (token == null && isWs && http.Request.Query.TryGetValue("x-api-token", out var qt)) token = qt.ToString();
            Auth.Decision d;
            lock (state.Sync) d = Auth.Authorize(state, token, out minted);
            if (d == Auth.Decision.Deny)
            {
                await Write(http, Reply.Error(403, "Forbidden", close: true));
                return;
            }
        }

        if (key != "GET /api/version")
        {
            string? ver = http.Request.Headers["X-API-Sem-Ver"].FirstOrDefault();
            if (ver == null && isWs && http.Request.Query.TryGetValue("x-api-sem-ver", out var qv)) ver = qv.ToString();
            if (ver != null)
            {
                if (!SemVer.TryParse(ver.Trim(), out var requested))
                {
                    await Write(http, Reply.BadRequest());
                    return;
                }
                string apiVersion;
                lock (state.Sync) apiVersion = state.ApiVersion;
                if (requested.Major != SemVer.Parse(apiVersion).Major)
                {
                    await Write(http, Reply.Error(405, "Incompatible API version"));
                    return;
                }
            }
        }

        if (matches.Count == 0)
        {
            await Write(http, Reply.BadRequest());
            return;
        }
        var match = matches.FirstOrDefault(m => m.route.Method == method);
        if (match.route == null)
        {
            resp.Headers["Allow"] = string.Join(", ", matches.Select(m => m.route.Method).Distinct());
            await Write(http, Reply.Error(405, "Method Not Allowed"));
            return;
        }
        if (match.route.MinApi != null)
        {
            SemVer device;
            lock (state.Sync) device = SemVer.Parse(state.ApiVersion);
            if (device < SemVer.Parse(match.route.MinApi))
            {
                await Write(http, Reply.BadRequest());
                return;
            }
        }

        if (isWs)
        {
            await hub.HandleAsync(http);
            return;
        }

        var ctx = new ApiContext(http, state, match.values) { AuthToken = minted };
        Reply reply;
        try
        {
            reply = await match.route.Handler(ctx);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        if (state.IsRebooting && reply.Status != 200)
        {
            http.Abort();
            return;
        }
        await Write(http, reply);
    }

    public static async Task Write(HttpContext http, Reply reply)
    {
        if (http.Response.HasStarted) return;
        var resp = http.Response;
        resp.StatusCode = reply.Status;
        if (reply.ContentType != null) resp.ContentType = reply.ContentType;
        foreach (var (k, v) in reply.Headers) resp.Headers[k] = v;
        if (reply.Close) resp.Headers.Connection = "close";
        resp.ContentLength = reply.Body.Length;
        await resp.Body.WriteAsync(reply.Body);
    }
}
