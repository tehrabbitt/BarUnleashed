// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using BarUnleashed.Core.Json;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Api;

internal enum RequestKind { Normal, Long, Upload }

/// <summary>Shared transport for all sub-clients: URL building, headers, timeouts, rate limit, error mapping.</summary>
internal sealed class BusyBarHttp
{
    public const string TokenHeader = "X-API-Token";
    public const string SemVerHeader = "X-API-Sem-Ver";

    private readonly HttpClient _http;
    private readonly string _base;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _lastStartTicks = long.MinValue;

    public BusyBarHttp(HttpClient http, Uri baseUri, string? apiToken, BusyBarClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri) throw new ArgumentException("Base URI must be absolute.", nameof(baseUri));
        _http = http;
        BaseUri = baseUri;
        _base = baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        ApiToken = apiToken;
        Options = options ?? BusyBarClientOptions.Default;
    }

    public Uri BaseUri { get; }
    public string? ApiToken { get; set; }
    public BusyBarClientOptions Options { get; }
    public JsonSerializerOptions JsonOptions => BusyBarJsonContext.Default.Options;

    public static string BuildPath(string path, params (string Key, string? Value)[] query)
    {
        var sb = new StringBuilder(path);
        var first = true;
        foreach (var (k, v) in query)
        {
            if (v is null) continue;
            sb.Append(first ? '?' : '&').Append(Uri.EscapeDataString(k)).Append('=').Append(Uri.EscapeDataString(v));
            first = false;
        }
        return sb.ToString();
    }

    public Uri ResolveUri(string pathAndQuery) => new(_base + pathAndQuery, UriKind.Absolute);

    public async Task<T> GetJsonAsync<T>(string pathAndQuery, JsonTypeInfo<T> type, CancellationToken ct, RequestKind kind = RequestKind.Normal)
    {
        using var resp = await SendAsync(HttpMethod.Get, pathAndQuery, null, kind, ct).ConfigureAwait(false);
        return await ReadJsonAsync(resp, type, ct).ConfigureAwait(false);
    }

    public async Task<TResp> SendJsonAsync<TReq, TResp>(HttpMethod method, string pathAndQuery, TReq body, JsonTypeInfo<TReq> reqType,
        JsonTypeInfo<TResp> respType, CancellationToken ct, RequestKind kind = RequestKind.Normal)
    {
        using var resp = await SendAsync(method, pathAndQuery, () => JsonBody(body, reqType), kind, ct).ConfigureAwait(false);
        return await ReadJsonAsync(resp, respType, ct).ConfigureAwait(false);
    }

    public async Task<T> SendForJsonAsync<T>(HttpMethod method, string pathAndQuery, JsonTypeInfo<T> respType, CancellationToken ct,
        RequestKind kind = RequestKind.Normal)
    {
        using var resp = await SendAsync(method, pathAndQuery, null, kind, ct).ConfigureAwait(false);
        return await ReadJsonAsync(resp, respType, ct).ConfigureAwait(false);
    }

    public async Task SendNoResultAsync(HttpMethod method, string pathAndQuery, CancellationToken ct, RequestKind kind = RequestKind.Normal)
    {
        using var resp = await SendAsync(method, pathAndQuery, null, kind, ct).ConfigureAwait(false);
    }

    public async Task SendJsonNoResultAsync<TReq>(HttpMethod method, string pathAndQuery, TReq body, JsonTypeInfo<TReq> reqType,
        CancellationToken ct, RequestKind kind = RequestKind.Normal)
    {
        using var resp = await SendAsync(method, pathAndQuery, () => JsonBody(body, reqType), kind, ct).ConfigureAwait(false);
    }

    public static HttpContent JsonBody<T>(T body, JsonTypeInfo<T> type)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, type);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    public async Task<T> ReadJsonAsync<T>(HttpResponseMessage resp, JsonTypeInfo<T> type, CancellationToken ct)
    {
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var path = resp.RequestMessage?.RequestUri?.AbsolutePath ?? "";
        var method = resp.RequestMessage?.Method.Method ?? "";
        try
        {
            var value = bytes.Length == 0 ? default : JsonSerializer.Deserialize(bytes, type);
            return value ?? throw new BusyBarApiException(resp.StatusCode, "Empty or null JSON reply", null, method, path);
        }
        catch (JsonException ex)
        {
            throw new BusyBarApiException(resp.StatusCode, "Malformed JSON reply: " + ex.Message, null, method, path, ex);
        }
    }

    /// <summary>
    /// Sends a request and returns the successful response; the caller disposes it.
    /// Non-success replies are mapped to <see cref="BusyBarApiException"/> and its subclasses.
    /// </summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, Func<HttpContent?>? content,
        RequestKind kind, CancellationToken ct, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        var timeout = kind switch
        {
            RequestKind.Long => Options.LongRequestTimeout,
            RequestKind.Upload => Options.UploadTimeout,
            _ => Options.RequestTimeout,
        };
        var attemptsLeft = kind == RequestKind.Upload ? 0 : Math.Max(0, Options.OverloadRetryCount);
        var path = StripQuery(pathAndQuery);

        while (true)
        {
            var resp = await SendOnceAsync(method, pathAndQuery, content?.Invoke(), kind, timeout, completion, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return resp;

            BusyBarApiException error;
            using (resp)
                error = await CreateErrorAsync(resp, method.Method, path, ct).ConfigureAwait(false);

            if (error is BusyBarResourceLimitException { IsOverload: true } && attemptsLeft-- > 0)
            {
                await Task.Delay(Options.OverloadRetryDelay, Options.TimeProvider, ct).ConfigureAwait(false);
                continue;
            }
            throw error;
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string pathAndQuery, HttpContent? content, RequestKind kind,
        TimeSpan timeout, HttpCompletionOption completion, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, ResolveUri(pathAndQuery)) { Content = content };
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
        request.Headers.ExpectContinue = false;
        if (kind == RequestKind.Upload)
            request.Headers.TransferEncodingChunked = false;
        if (!string.IsNullOrEmpty(ApiToken))
            request.Headers.TryAddWithoutValidation(TokenHeader, ApiToken);
        if (!string.IsNullOrEmpty(Options.ApiSemVer))
            request.Headers.TryAddWithoutValidation(SemVerHeader, Options.ApiSemVer);

        await ThrottleAsync(ct).ConfigureAwait(false);

        using var timeoutCts = timeout == Timeout.InfiniteTimeSpan ? null : new CancellationTokenSource(timeout, Options.TimeProvider);
        using var linked = timeoutCts is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var token = linked?.Token ?? ct;
        var path = StripQuery(pathAndQuery);
        try
        {
            return await _http.SendAsync(request, completion, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new BusyBarTimeoutException(method.Method, path, timeout == Timeout.InfiniteTimeSpan ? _http.Timeout : timeout, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new BusyBarConnectionException(method.Method, path, ex);
        }
    }

    private async Task ThrottleAsync(CancellationToken ct)
    {
        var interval = Options.MinRequestInterval;
        if (interval <= TimeSpan.Zero) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var tp = Options.TimeProvider;
            var now = tp.GetTimestamp();
            if (_lastStartTicks != long.MinValue)
            {
                var elapsed = tp.GetElapsedTime(_lastStartTicks, now);
                if (elapsed < interval)
                {
                    await Task.Delay(interval - elapsed, tp, ct).ConfigureAwait(false);
                    now = tp.GetTimestamp();
                }
            }
            _lastStartTicks = now;
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static async Task<BusyBarApiException> CreateErrorAsync(HttpResponseMessage resp, string method, string path, CancellationToken ct)
    {
        string body;
        try { body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { body = ""; }

        var (error, code) = ParseError(body);
        error ??= string.IsNullOrWhiteSpace(body) ? resp.ReasonPhrase : body.Trim();

        return (int)resp.StatusCode switch
        {
            403 => new BusyBarForbiddenException(error, code, method, path),
            405 when string.Equals(error?.Trim(), "Incompatible API version", StringComparison.OrdinalIgnoreCase)
                => new BusyBarIncompatibleVersionException(error, code, method, path),
            508 => new BusyBarResourceLimitException(error, code, method, path),
            _ => new BusyBarApiException(resp.StatusCode, error, code, method, path),
        };
    }

    internal static (string? Error, string? Code) ParseError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, null);
        try
        {
            var e = JsonSerializer.Deserialize(body, BusyBarJsonContext.Default.ErrorResponse);
            if (e is not null && (e.Error is not null || e.ErrorCode is not null))
                return (e.Error, e.ErrorCode);
        }
        catch (JsonException)
        {
        }
        return (null, null);
    }

    private static string StripQuery(string pathAndQuery)
    {
        var i = pathAndQuery.IndexOf('?');
        return i < 0 ? pathAndQuery : pathAndQuery[..i];
    }
}
