// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Text;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Timer;

namespace BarUnleashed.Core.Tests;

public sealed record CapturedRequest(
    HttpMethod Method,
    Uri Uri,
    Dictionary<string, string[]> Headers,
    byte[]? Body,
    string? ContentType,
    long? ContentLength,
    bool? Chunked,
    bool? ExpectContinue)
{
    public string PathAndQuery => Uri.PathAndQuery;
    public string Path => Uri.AbsolutePath;
    public string? BodyText => Body is null ? null : Encoding.UTF8.GetString(Body);
    public bool HasHeader(string name) => Headers.ContainsKey(name);
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? string.Join(",", v) : null;
}

public sealed class FakeHandler : HttpMessageHandler
{
    private readonly List<Func<CapturedRequest, HttpResponseMessage?>> _routes = [];
    public List<CapturedRequest> Requests { get; } = [];
    public CapturedRequest Last => Requests[^1];

    public FakeHandler On(Func<CapturedRequest, bool> match, Func<HttpResponseMessage> respond)
    {
        _routes.Add(r => match(r) ? respond() : null);
        return this;
    }

    public FakeHandler On(string method, string path, int status, string body, string contentType = "application/json") =>
        On(r => r.Method.Method == method && r.Path == path, () => Response(status, body, contentType));

    public FakeHandler Json(string method, string path, string body) => On(method, path, 200, body);

    public FakeHandler Sequence(string method, string path, params Func<HttpResponseMessage>[] responses)
    {
        var i = 0;
        return On(r => r.Method.Method == method && r.Path == path, () => responses[Math.Min(i++, responses.Length - 1)]());
    }

    public static HttpResponseMessage Response(int status, string body, string contentType = "application/json") =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[]? body = null;
        if (request.Content is not null)
        {
            using var ms = new MemoryStream();
            await request.Content.CopyToAsync(ms, cancellationToken);
            body = ms.ToArray();
        }
        var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
        var captured = new CapturedRequest(request.Method, request.RequestUri!, headers, body,
            request.Content?.Headers.ContentType?.MediaType, request.Content?.Headers.ContentLength,
            request.Headers.TransferEncodingChunked, request.Headers.ExpectContinue);
        Requests.Add(captured);
        for (var i = _routes.Count - 1; i >= 0; i--)
        {
            var resp = _routes[i](captured);
            if (resp is not null)
            {
                resp.RequestMessage = request;
                return resp;
            }
        }
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = new StringContent("{\"result\":\"OK\"}\n", Encoding.UTF8, "application/json"),
        };
    }
}

public static class TestClient
{
    public static readonly Uri Base = new("http://10.0.4.20/");

    public static BusyBarClientOptions FastOptions => new()
    {
        MinRequestInterval = TimeSpan.Zero,
        OverloadRetryDelay = TimeSpan.Zero,
    };

    public static (BusyBarClient Client, FakeHandler Handler) Create(string? token = null, BusyBarClientOptions? options = null)
    {
        var handler = new FakeHandler();
        var client = new BusyBarClient(new HttpClient(handler), Base, token, options ?? FastOptions);
        return (client, handler);
    }
}

public sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

public sealed class FixedClock(long nowMs) : IDeviceClock
{
    public long Now { get; set; } = nowMs;
    public long NowUnixMs() => Now;
    public void Advance(long ms) => Now += ms;
}
