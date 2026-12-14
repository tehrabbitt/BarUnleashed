// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net;

namespace BarUnleashed.Link.Http;

/// <summary>
/// Spaces operations per key (one key per device) so that at most RequestsPerSecond start in any one second.
/// Callers are released in arrival order.
/// </summary>
public sealed class AsyncRateLimiter
{
    private readonly ConcurrentDictionary<string, Slot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time;

    public AsyncRateLimiter(double requestsPerSecond = 2, TimeProvider? timeProvider = null)
    {
        if (requestsPerSecond <= 0 || double.IsNaN(requestsPerSecond)) throw new ArgumentOutOfRangeException(nameof(requestsPerSecond));
        Interval = TimeSpan.FromSeconds(1 / requestsPerSecond);
        _time = timeProvider ?? TimeProvider.System;
    }

    public TimeSpan Interval { get; }

    public async ValueTask WaitAsync(string key, CancellationToken cancellationToken = default)
    {
        var slot = _slots.GetOrAdd(key, _ => new Slot());
        var nowTicks = _time.GetElapsedTime(0, _time.GetTimestamp()).Ticks;
        long start;
        lock (slot)
        {
            start = Math.Max(nowTicks, slot.NextTicks);
            slot.NextTicks = start + Interval.Ticks;
        }
        var wait = TimeSpan.FromTicks(start - nowTicks);
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
    }

    private sealed class Slot
    {
        public long NextTicks = long.MinValue;
    }
}

/// <summary>
/// HttpClient handler that limits each device (keyed by scheme, host and port) to a request rate, and optionally retries
/// idempotent requests the bar rejected with 508 (overloaded).
/// </summary>
public sealed class DeviceRateLimitingHandler : DelegatingHandler
{
    public const HttpStatusCode ResourceLimitReached = (HttpStatusCode)508;

    private readonly AsyncRateLimiter _limiter;
    private readonly TimeProvider _time;

    public DeviceRateLimitingHandler(double requestsPerSecond = 2, TimeProvider? timeProvider = null)
        : this(new AsyncRateLimiter(requestsPerSecond, timeProvider), timeProvider)
    {
    }

    public DeviceRateLimitingHandler(AsyncRateLimiter limiter, TimeProvider? timeProvider = null)
    {
        _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
        _time = timeProvider ?? TimeProvider.System;
    }

    public int MaxRetriesOn508 { get; init; } = 2;

    public TimeSpan RetryDelayOn508 { get; init; } = TimeSpan.FromSeconds(1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.RequestUri is { IsAbsoluteUri: true } u ? u.GetLeftPart(UriPartial.Authority) : string.Empty;
        var retryable = request.Content is null && (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head);
        for (var attempt = 0; ; attempt++)
        {
            await _limiter.WaitAsync(key, cancellationToken).ConfigureAwait(false);
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != ResourceLimitReached || !retryable || attempt >= MaxRetriesOn508)
                return response;
            response.Dispose();
            await Task.Delay(RetryDelayOn508, _time, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>Adds X-API-Token when a token is set. Never use it for USB endpoints: a wrong token there causes 403.</summary>
public sealed class ApiTokenHandler : DelegatingHandler
{
    public const string HeaderName = "X-API-Token";

    private readonly Func<string?> _token;

    public ApiTokenHandler(string? token) : this(() => token)
    {
    }

    public ApiTokenHandler(Func<string?> tokenProvider) => _token = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var t = _token();
        if (!string.IsNullOrEmpty(t) && !request.Headers.Contains(HeaderName))
            request.Headers.TryAddWithoutValidation(HeaderName, t);
        return base.SendAsync(request, cancellationToken);
    }
}
