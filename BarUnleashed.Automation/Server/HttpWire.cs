// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;

namespace BarUnleashed.Automation.Server;

public sealed class HttpRequestData
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public string Query { get; init; } = "";
    public required Dictionary<string, string> Headers { get; init; }
    public byte[] Body { get; init; } = [];
    public required IPEndPoint Remote { get; init; }

    public string? Header(string name) => Headers.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;
}

public sealed class HttpResponseData(int status, string contentType, byte[] body)
{
    public int Status { get; } = status;
    public string ContentType { get; } = contentType;
    public byte[] Body { get; } = body;
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static HttpResponseData Text(int status, string text, string contentType = "text/plain; charset=utf-8") =>
        new(status, contentType, Encoding.UTF8.GetBytes(text));
}

internal sealed class HttpWireException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed record HttpLimits
{
    public int MaxRequestLineBytes { get; init; } = 2048;
    public int MaxHeaderBytes { get; init; } = 8192;
    public int MaxHeaderCount { get; init; } = 50;
    public int MaxBodyBytes { get; init; } = 128 * 1024;
    public TimeSpan HeaderTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan BodyTimeout { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>Strict HTTP/1.1 request reader and response writer. One request per connection, Content-Length bodies only.</summary>
internal static class HttpWire
{
    public static async Task<HttpRequestData> ReadRequestAsync(Stream stream, IPEndPoint remote, HttpLimits limits, CancellationToken ct)
    {
        using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        headerCts.CancelAfter(limits.HeaderTimeout);
        var buffer = new byte[limits.MaxHeaderBytes + limits.MaxRequestLineBytes];
        var filled = 0;
        var headerEnd = -1;
        try
        {
            while (headerEnd < 0)
            {
                if (filled == buffer.Length) throw new HttpWireException(431, "Request header too large.");
                var n = await stream.ReadAsync(buffer.AsMemory(filled), headerCts.Token).ConfigureAwait(false);
                if (n == 0) throw new HttpWireException(400, "Connection closed before the request was complete.");
                var searchFrom = Math.Max(0, filled - 3);
                filled += n;
                headerEnd = IndexOfHeaderEnd(buffer, searchFrom, filled);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpWireException(408, "Request header timeout.");
        }

        var head = Encoding.Latin1.GetString(buffer, 0, headerEnd);
        var lines = head.Split("\r\n");
        if (lines[0].Length > limits.MaxRequestLineBytes) throw new HttpWireException(414, "Request line too long.");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            throw new HttpWireException(400, "Malformed request line.");
        var method = parts[0];
        if (method.Length is 0 or > 10 || !method.All(char.IsAsciiLetterUpper)) throw new HttpWireException(400, "Malformed method.");
        var target = parts[1];
        if (!target.StartsWith('/')) throw new HttpWireException(400, "Only origin-form request targets are accepted.");

        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (lines.Length - 1 > limits.MaxHeaderCount) throw new HttpWireException(431, "Too many headers.");
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            var colon = line.IndexOf(':');
            if (colon <= 0 || line[0] is ' ' or '\t') throw new HttpWireException(400, "Malformed header.");
            var name = line[..colon].ToLowerInvariant();
            if (!name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new HttpWireException(400, "Malformed header name.");
            var value = line[(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out var existing))
            {
                if (name is "host" or "content-length" or "authorization" or "origin" or "content-type")
                    throw new HttpWireException(400, $"Duplicate {name} header.");
                headers[name] = existing + ", " + value;
            }
            else headers[name] = value;
        }

        if (headers.ContainsKey("transfer-encoding")) throw new HttpWireException(501, "Transfer-Encoding is not supported; send Content-Length.");
        var length = 0;
        if (headers.TryGetValue("content-length", out var cl))
        {
            if (!int.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length < 0)
                throw new HttpWireException(400, "Bad Content-Length.");
            if (length > limits.MaxBodyBytes) throw new HttpWireException(413, $"Body larger than {limits.MaxBodyBytes} bytes.");
        }

        var body = new byte[length];
        var already = filled - (headerEnd + 4);
        if (already > length) throw new HttpWireException(400, "More data than Content-Length.");
        Buffer.BlockCopy(buffer, headerEnd + 4, body, 0, already);
        if (already < length)
        {
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bodyCts.CancelAfter(limits.BodyTimeout);
            try { await stream.ReadExactlyAsync(body.AsMemory(already), bodyCts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpWireException(408, "Request body timeout."); }
            catch (EndOfStreamException) { throw new HttpWireException(400, "Body shorter than Content-Length."); }
        }

        var q = target.IndexOf('?');
        var rawPath = q < 0 ? target : target[..q];
        string path;
        try { path = Uri.UnescapeDataString(rawPath); }
        catch (UriFormatException) { throw new HttpWireException(400, "Bad path encoding."); }
        if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.Any(char.IsControl))
            throw new HttpWireException(400, "Bad path.");

        return new HttpRequestData
        {
            Method = method,
            Path = path,
            Query = q < 0 ? "" : target[(q + 1)..],
            Headers = headers,
            Body = body,
            Remote = remote,
        };
    }

    private static int IndexOfHeaderEnd(byte[] b, int from, int to)
    {
        for (var i = from; i + 3 < to; i++)
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
        return -1;
    }

    public static async Task WriteResponseAsync(Stream stream, HttpResponseData r, bool headOnly, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(r.Status).Append(' ').Append(ReasonPhrase(r.Status)).Append("\r\n");
        sb.Append("Content-Type: ").Append(r.ContentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(r.Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Connection: close\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Referrer-Policy: no-referrer\r\n");
        sb.Append("Cross-Origin-Resource-Policy: same-origin\r\n");
        foreach (var (k, v) in r.Headers) sb.Append(k).Append(": ").Append(v).Append("\r\n");
        sb.Append("\r\n");
        var head = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        if (!headOnly && r.Body.Length > 0) await stream.WriteAsync(r.Body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static string ReasonPhrase(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        204 => "No Content",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        408 => "Request Timeout",
        409 => "Conflict",
        413 => "Payload Too Large",
        414 => "URI Too Long",
        415 => "Unsupported Media Type",
        421 => "Misdirected Request",
        422 => "Unprocessable Content",
        429 => "Too Many Requests",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        501 => "Not Implemented",
        503 => "Service Unavailable",
        _ => "Status",
    };
}
