// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace BarUnleashed.Ble.Http;

/// <summary>Writes an HttpRequestMessage as HTTP/1.1 bytes for the GATT tunnel: Host, Content-Length, Connection: close, never chunked.</summary>
public static class HttpRequestSerializer
{
    public const string DefaultHost = "busybar";

    private static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Connection", "Keep-Alive", "Transfer-Encoding", "TE", "Trailer", "Upgrade", "Expect",
        "Proxy-Connection", "Proxy-Authorization", "Content-Length", "X-API-Token",
    };

    private static readonly HashSet<string> BodyMethods = new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "PATCH" };

    public static async Task<byte[]> SerializeAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return Serialize(request, body);
    }

    public static byte[] Serialize(HttpRequestMessage request, ReadOnlySpan<byte> body)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("The request has no URI.");
        string target, host;
        if (uri.IsAbsoluteUri)
        {
            target = uri.PathAndQuery;
            host = uri.IsDefaultPort ? uri.IdnHost : uri.IdnHost + ":" + uri.Port;
        }
        else
        {
            target = uri.OriginalString.StartsWith('/') ? uri.OriginalString : "/" + uri.OriginalString;
            host = DefaultHost;
        }
        if (string.IsNullOrEmpty(target)) target = "/";

        var sb = new StringBuilder(256);
        sb.Append(request.Method.Method).Append(' ').Append(target).Append(" HTTP/1.1\r\n");
        AppendHeader(sb, "Host", host);
        foreach (var h in request.Headers)
        {
            if (Dropped.Contains(h.Key)) continue;
            AppendHeader(sb, h.Key, Join(h.Key, h.Value));
        }
        if (request.Content is not null)
        {
            foreach (var h in request.Content.Headers)
            {
                if (Dropped.Contains(h.Key)) continue;
                AppendHeader(sb, h.Key, Join(h.Key, h.Value));
            }
        }
        if (body.Length > 0 || request.Content is not null || BodyMethods.Contains(request.Method.Method))
            AppendHeader(sb, "Content-Length", body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppendHeader(sb, "Connection", "close");
        sb.Append("\r\n");

        var head = Encoding.Latin1.GetBytes(sb.ToString());
        var result = new byte[head.Length + body.Length];
        head.CopyTo(result, 0);
        body.CopyTo(result.AsSpan(head.Length));
        return result;
    }

    private static string Join(string name, IEnumerable<string> values) =>
        string.Join(name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase) ? " " : ", ", values);

    private static void AppendHeader(StringBuilder sb, string name, string value)
    {
        if (name.AsSpan().IndexOfAny("\r\n:") >= 0 || value.AsSpan().IndexOfAny('\r', '\n') >= 0)
            throw new ArgumentException($"Header {name} contains a line break.");
        sb.Append(name).Append(": ").Append(value).Append("\r\n");
    }
}
