// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;

namespace BarUnleashed.Ble.Http;

/// <summary>
/// HttpMessageHandler that sends every request through a BleHttpTunnel. Errors surface as HttpRequestException
/// whose InnerException is a BleTransportException. Disposing the handler leaves the tunnel alone unless asked.
/// </summary>
public sealed class BleHttpHandler : HttpMessageHandler
{
    /// <summary>Set on a request to wait for the answer without the tunnel's response timeout.</summary>
    public static readonly HttpRequestOptionsKey<bool> NoTimeoutOption = new("BarUnleashed.Ble.NoTimeout");

    /// <summary>Set on a request to receive upload and download progress for that request.</summary>
    public static readonly HttpRequestOptionsKey<IProgress<BleTransferProgress>> ProgressOption = new("BarUnleashed.Ble.Progress");

    private static readonly HashSet<string> SkippedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Transfer-Encoding", "Content-Length",
    };

    private readonly BleHttpTunnel _tunnel;
    private readonly bool _disposeTunnel;

    public BleHttpHandler(BleHttpTunnel tunnel, bool disposeTunnel = false)
    {
        _tunnel = tunnel ?? throw new ArgumentNullException(nameof(tunnel));
        _disposeTunnel = disposeTunnel;
    }

    public BleHttpTunnel Tunnel => _tunnel;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var path = request.RequestUri is { IsAbsoluteUri: true } u ? u.PathAndQuery : request.RequestUri?.OriginalString ?? "/";
        if (request.Content?.Headers.ContentLength is long declared && declared > _tunnel.Options.MaxRequestBytes)
            throw Wrap(new BleTransportException(BleErrorKind.TooLarge));

        byte[] bytes;
        try
        {
            bytes = await HttpRequestSerializer.SerializeAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            throw new HttpRequestException(ex.Message, ex);
        }

        request.Options.TryGetValue(NoTimeoutOption, out var noTimeout);
        request.Options.TryGetValue(ProgressOption, out var progress);
        ParsedHttpResponse parsed;
        try
        {
            parsed = await _tunnel.SendAsync(bytes, request.Method.Method, path, noTimeout, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (BleTransportException ex)
        {
            throw Wrap(ex);
        }
        catch (ObjectDisposedException ex)
        {
            throw Wrap(new BleTransportException(BleErrorKind.NotConnected, null, ex));
        }

        var response = new HttpResponseMessage((HttpStatusCode)parsed.StatusCode)
        {
            ReasonPhrase = parsed.ReasonPhrase,
            Version = parsed.Version,
            RequestMessage = request,
        };
        var content = new ByteArrayContent(parsed.Body);
        foreach (var (name, value) in parsed.Headers)
        {
            if (SkippedResponseHeaders.Contains(name)) continue;
            if (!response.Headers.TryAddWithoutValidation(name, value))
                content.Headers.TryAddWithoutValidation(name, value);
        }
        response.Content = content;
        return response;
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(request, cancellationToken).GetAwaiter().GetResult();

    private static HttpRequestException Wrap(BleTransportException ex)
    {
        var kind = ex.Kind switch
        {
            BleErrorKind.ResponseInvalid => HttpRequestError.InvalidResponse,
            BleErrorKind.TooLarge or BleErrorKind.UnsupportedOverBle => HttpRequestError.Unknown,
            _ => HttpRequestError.ConnectionError,
        };
        return new HttpRequestException(kind, ex.Message, ex);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _disposeTunnel) _tunnel.DisposeAsync().AsTask().GetAwaiter().GetResult();
        base.Dispose(disposing);
    }
}
