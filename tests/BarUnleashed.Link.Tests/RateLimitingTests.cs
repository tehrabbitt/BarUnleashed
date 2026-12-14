// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Link.Http;

namespace BarUnleashed.Link.Tests;

public class RateLimitingTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string Uri, TimeSpan At, string? Token)> Calls { get; } = [];
        public Queue<HttpStatusCode> Statuses { get; } = new();
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Calls)
            {
                request.Headers.TryGetValues(ApiTokenHandler.HeaderName, out var t);
                Calls.Add((request.RequestUri!.ToString(), _sw.Elapsed, t?.FirstOrDefault()));
            }
            var code = Statuses.Count > 0 ? Statuses.Dequeue() : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(code));
        }
    }

    [Fact]
    public async Task Limiter_SpacesCallsPerKey()
    {
        var limiter = new AsyncRateLimiter(10);
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => limiter.WaitAsync("a").AsTask()));
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(380), $"elapsed {sw.Elapsed}");

        sw.Restart();
        await limiter.WaitAsync("b");
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task Handler_DefaultTwoPerSecondPerDevice()
    {
        var inner = new RecordingHandler();
        using var client = new HttpClient(new DeviceRateLimitingHandler { InnerHandler = inner });
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(
            client.GetAsync("http://10.0.4.20/api/a"),
            client.GetAsync("http://10.0.4.20/api/b"),
            client.GetAsync("http://10.0.4.20/api/c"),
            client.GetAsync("http://192.0.2.5/api/a"));
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(950), $"elapsed {sw.Elapsed}");
        var usb = inner.Calls.Where(c => c.Uri.Contains("10.0.4.20")).Select(c => c.At).OrderBy(t => t).ToArray();
        Assert.True(usb[2] - usb[0] >= TimeSpan.FromMilliseconds(950));
        var lan = inner.Calls.Single(c => c.Uri.Contains("192.0.2.5")).At;
        Assert.True(lan < TimeSpan.FromMilliseconds(300), $"lan at {lan}");
    }

    [Fact]
    public async Task Handler_Retries508_OnGetOnly()
    {
        var inner = new RecordingHandler();
        using var client = new HttpClient(new DeviceRateLimitingHandler(50) { InnerHandler = inner, RetryDelayOn508 = TimeSpan.FromMilliseconds(10) });
        inner.Statuses.Enqueue((HttpStatusCode)508);
        inner.Statuses.Enqueue(HttpStatusCode.OK);
        var r = await client.GetAsync("http://h/api/x");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(2, inner.Calls.Count);

        inner.Calls.Clear();
        inner.Statuses.Enqueue((HttpStatusCode)508);
        var p = await client.PostAsync("http://h/api/x", new StringContent("{}"));
        Assert.Equal((HttpStatusCode)508, p.StatusCode);
        Assert.Single(inner.Calls);
    }

    [Fact]
    public async Task Transport_SendsTokenOnLanOnly()
    {
        var lan = new NetworkDeviceTransport(new DeviceEndpoint(new Uri("http://192.0.2.5"), TransportKind.Lan) { Token = "tok" });
        var usb = new NetworkDeviceTransport(new DeviceEndpoint(new Uri("http://10.0.4.20"), TransportKind.Usb) { Token = "tok" });
        Assert.Equal("tok", lan.EffectiveToken);
        Assert.Null(usb.EffectiveToken);

        var inner = new RecordingHandler();
        using var client = new HttpClient(new ApiTokenHandler(lan.EffectiveToken) { InnerHandler = inner });
        await client.GetAsync("http://192.0.2.5/api/name");
        Assert.Equal("tok", inner.Calls[0].Token);

        using var none = new HttpClient(new ApiTokenHandler(usb.EffectiveToken) { InnerHandler = inner });
        await none.GetAsync("http://10.0.4.20/api/name");
        Assert.Null(inner.Calls[1].Token);

        using var real = usb.CreateHttpClient();
        Assert.Equal(new Uri("http://10.0.4.20"), real.BaseAddress);
        Assert.False(real.DefaultRequestHeaders.ExpectContinue);
    }
}
