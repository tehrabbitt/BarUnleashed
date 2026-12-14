// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace BarUnleashed.Link.Stream;

/// <summary>Byte source for the state stream. WebSocket today; a BLE reassembler can implement the same contract later.</summary>
public interface IStateStreamTransport : IAsyncDisposable
{
    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Returns one complete serialized State message, or null when the peer closed the stream.</summary>
    ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken);

    Task SendTextAsync(string text, CancellationToken cancellationToken);
}

public sealed class StreamTransportException : Exception
{
    public StreamTransportException(string message, HttpStatusCode? statusCode = null, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;

    public HttpStatusCode? StatusCode { get; }
}

public sealed class WebSocketStateStreamTransport : IStateStreamTransport
{
    public const string Path = "/api/status/ws";
    public const int MaxMessageBytes = 1 << 20;

    private readonly Uri _uri;
    private readonly ClientWebSocket _socket = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly byte[] _buffer = new byte[16 * 1024];

    public WebSocketStateStreamTransport(Uri baseUri, string? token)
    {
        _uri = BuildUri(baseUri, token);
        _socket.Options.KeepAliveInterval = TimeSpan.Zero;
        _socket.Options.CollectHttpResponseDetails = true;
        _socket.Options.Proxy = null;
    }

    public Uri Uri => _uri;

    public static Uri BuildUri(Uri baseUri, string? token)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        var scheme = baseUri.Scheme switch
        {
            "https" or "wss" => "wss",
            _ => "ws",
        };
        var b = new UriBuilder(baseUri) { Scheme = scheme, Path = Path, Query = string.Empty, Fragment = string.Empty };
        if (baseUri.IsDefaultPort) b.Port = -1;
        if (!string.IsNullOrEmpty(token)) b.Query = "x-api-token=" + Uri.EscapeDataString(token);
        return b.Uri;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _socket.ConnectAsync(_uri, cancellationToken).ConfigureAwait(false);
        }
        catch (WebSocketException ex)
        {
            var code = _socket.HttpStatusCode;
            throw new StreamTransportException(
                code == 0 ? ex.Message : $"WebSocket upgrade refused with HTTP {(int)code}.",
                code == 0 ? null : code,
                ex);
        }
    }

    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult r;
            try
            {
                r = await _socket.ReceiveAsync(_buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (WebSocketException ex)
            {
                throw new StreamTransportException("WebSocket connection lost: " + ex.Message, null, ex);
            }
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(_buffer, 0, r.Count);
            if (ms.Length > MaxMessageBytes) throw new StreamTransportException("State message too large.");
            if (!r.EndOfMessage) continue;
            if (r.MessageType == WebSocketMessageType.Text)
            {
                ms.SetLength(0);
                continue;
            }
            return ms.ToArray();
        }
    }

    public async Task SendTextAsync(string text, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
        }
        catch (WebSocketException ex)
        {
            throw new StreamTransportException("WebSocket send failed: " + ex.Message, null, ex);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
        }
        _socket.Dispose();
        _sendLock.Dispose();
    }
}
