// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;

namespace BarUnleashed.Ble.Http;

public sealed class HttpResponseFormatException(string message) : Exception(message);

public sealed record ParsedHttpResponse(
    int StatusCode,
    string ReasonPhrase,
    Version Version,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[] Body);

public enum HttpBodyFraming
{
    Unknown,
    None,
    ContentLength,
    Chunked,
    UntilClose,
}

/// <summary>
/// Incremental HTTP/1.1 response parser. Feed bytes in any split; IsComplete turns true when the message ends.
/// Bodies delimited by connection close need CompleteAtClose. Interim 1xx responses are skipped.
/// </summary>
public sealed class HttpResponseParser
{
    private readonly bool _isHead;
    private readonly MemoryStream _head = new();
    private readonly MemoryStream _body = new();
    private readonly MemoryStream _raw = new();
    private int _rawPos;
    private long _expected;
    private ChunkState _chunk = ChunkState.Size;
    private long _chunkRemaining;
    private int _status;
    private string _reason = "";
    private Version _version = HttpVersion.Version11;
    private List<KeyValuePair<string, string>> _headers = [];

    public HttpResponseParser(bool isHeadRequest = false) => _isHead = isHeadRequest;

    public int MaxHeaderBytes { get; init; } = 16 * 1024;
    public long MaxBodyBytes { get; init; } = 16 * 1024 * 1024;

    public bool HeadersComplete { get; private set; }
    public HttpBodyFraming Framing { get; private set; }
    public bool IsComplete { get; private set; }

    /// <summary>Bytes that arrived after the end of the message. Non-zero means the stream is out of step.</summary>
    public int ExcessBytes { get; private set; }

    public long BodyBytesReceived => _body.Length;

    /// <summary>Expected body length when known from Content-Length, else null.</summary>
    public long? ExpectedBodyBytes => Framing == HttpBodyFraming.ContentLength ? _expected : null;

    public int StatusCode => _status;

    public bool Feed(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            if (IsComplete)
            {
                ExcessBytes += data.Length;
                return true;
            }
            if (!HeadersComplete)
            {
                var used = FeedHead(data);
                data = data[used..];
                continue;
            }
            switch (Framing)
            {
                case HttpBodyFraming.ContentLength:
                    {
                        var take = (int)Math.Min(data.Length, _expected - _body.Length);
                        _body.Write(data[..take]);
                        data = data[take..];
                        if (_body.Length == _expected) IsComplete = true;
                        break;
                    }
                case HttpBodyFraming.UntilClose:
                    _body.Write(data);
                    if (_body.Length > MaxBodyBytes) throw new HttpResponseFormatException("Response body too large.");
                    data = default;
                    break;
                case HttpBodyFraming.Chunked:
                    _raw.Write(data);
                    data = default;
                    ParseChunks();
                    break;
                default:
                    IsComplete = true;
                    break;
            }
        }
        return IsComplete;
    }

    /// <summary>The peer closed the connection. Completes a close-delimited body, fails any other unfinished message.</summary>
    public void CompleteAtClose()
    {
        if (IsComplete) return;
        if (HeadersComplete && Framing == HttpBodyFraming.UntilClose)
        {
            IsComplete = true;
            return;
        }
        throw new HttpResponseFormatException(HeadersComplete ? "Connection closed before the body was complete." : "Connection closed before the headers were complete.");
    }

    public ParsedHttpResponse GetResponse()
    {
        if (!IsComplete) throw new InvalidOperationException("The response is not complete.");
        return new ParsedHttpResponse(_status, _reason, _version, _headers, _body.ToArray());
    }

    private int FeedHead(ReadOnlySpan<byte> data)
    {
        var before = (int)_head.Length;
        _head.Write(data);
        var buf = _head.GetBuffer().AsSpan(0, (int)_head.Length);
        var start = Math.Max(0, before - 3);
        var end = -1;
        var termLen = 0;
        for (var i = start; i < buf.Length; i++)
        {
            if (buf[i] != (byte)'\n') continue;
            if (i >= 1 && buf[i - 1] == (byte)'\n') { end = i - 1; termLen = 2; break; }
            if (i >= 3 && buf[i - 1] == (byte)'\r' && buf[i - 2] == (byte)'\n' && buf[i - 3] == (byte)'\r') { end = i - 3; termLen = 4; break; }
        }
        if (end < 0)
        {
            if (_head.Length > MaxHeaderBytes) throw new HttpResponseFormatException("Response headers too large.");
            return data.Length;
        }
        var headEnd = end + termLen;
        var consumedFromData = headEnd - before;
        ParseHead(Encoding.Latin1.GetString(buf[..end]));
        _head.SetLength(0);
        if (_status is >= 100 and < 200)
        {
            _headers = [];
            return consumedFromData;
        }
        HeadersComplete = true;
        DecideFraming();
        if (Framing == HttpBodyFraming.None || (Framing == HttpBodyFraming.ContentLength && _expected == 0)) IsComplete = true;
        return consumedFromData;
    }

    private void ParseHead(string text)
    {
        var lines = text.Split('\n');
        var status = lines[0].TrimEnd('\r');
        var parts = status.Split(' ', 3);
        if (parts.Length < 2 || !parts[0].StartsWith("HTTP/", StringComparison.Ordinal)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var code) || code < 100 || code > 999)
            throw new HttpResponseFormatException($"Invalid status line: {Truncate(status)}");
        _status = code;
        _reason = parts.Length > 2 ? parts[2] : "";
        _version = parts[0] == "HTTP/1.0" ? HttpVersion.Version10 : HttpVersion.Version11;
        _headers = [];
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line[0] is ' ' or '\t')
            {
                if (_headers.Count > 0)
                {
                    var last = _headers[^1];
                    _headers[^1] = new(last.Key, last.Value + " " + line.Trim());
                }
                continue;
            }
            var colon = line.IndexOf(':');
            if (colon <= 0) throw new HttpResponseFormatException($"Invalid header line: {Truncate(line)}");
            _headers.Add(new(line[..colon].Trim(), line[(colon + 1)..].Trim()));
        }
    }

    private void DecideFraming()
    {
        if (_isHead || _status == 204 || _status == 304)
        {
            Framing = HttpBodyFraming.None;
            return;
        }
        var te = _headers.Where(h => h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).LastOrDefault();
        if (te is not null && te.Split(',').Select(s => s.Trim()).LastOrDefault()?.Equals("chunked", StringComparison.OrdinalIgnoreCase) == true)
        {
            Framing = HttpBodyFraming.Chunked;
            return;
        }
        var lengths = _headers.Where(h => h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).Distinct().ToList();
        if (lengths.Count > 1) throw new HttpResponseFormatException("Conflicting Content-Length headers.");
        if (lengths.Count == 1)
        {
            if (!long.TryParse(lengths[0], NumberStyles.None, CultureInfo.InvariantCulture, out var len))
                throw new HttpResponseFormatException($"Invalid Content-Length: {Truncate(lengths[0])}");
            if (len > MaxBodyBytes) throw new HttpResponseFormatException("Response body too large.");
            _expected = len;
            Framing = HttpBodyFraming.ContentLength;
            return;
        }
        Framing = HttpBodyFraming.UntilClose;
    }

    private enum ChunkState { Size, Data, DataEnd, Trailer }

    private void ParseChunks()
    {
        var buf = _raw.GetBuffer().AsSpan(0, (int)_raw.Length);
        while (!IsComplete)
        {
            switch (_chunk)
            {
                case ChunkState.Size:
                    {
                        var nl = buf[_rawPos..].IndexOf((byte)'\n');
                        if (nl < 0) { Guard(buf.Length - _rawPos); return; }
                        var line = Encoding.Latin1.GetString(buf.Slice(_rawPos, nl)).TrimEnd('\r');
                        _rawPos += nl + 1;
                        var semi = line.IndexOf(';');
                        if (semi >= 0) line = line[..semi];
                        if (!long.TryParse(line.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _chunkRemaining) || _chunkRemaining < 0)
                            throw new HttpResponseFormatException($"Invalid chunk size: {Truncate(line)}");
                        if (_body.Length + _chunkRemaining > MaxBodyBytes) throw new HttpResponseFormatException("Response body too large.");
                        _chunk = _chunkRemaining == 0 ? ChunkState.Trailer : ChunkState.Data;
                        break;
                    }
                case ChunkState.Data:
                    {
                        var avail = buf.Length - _rawPos;
                        if (avail == 0) return;
                        var take = (int)Math.Min(avail, _chunkRemaining);
                        _body.Write(buf.Slice(_rawPos, take));
                        _rawPos += take;
                        _chunkRemaining -= take;
                        if (_chunkRemaining == 0) _chunk = ChunkState.DataEnd;
                        break;
                    }
                case ChunkState.DataEnd:
                    {
                        var nl = buf[_rawPos..].IndexOf((byte)'\n');
                        if (nl < 0) { Guard(buf.Length - _rawPos); return; }
                        _rawPos += nl + 1;
                        _chunk = ChunkState.Size;
                        break;
                    }
                case ChunkState.Trailer:
                    {
                        var nl = buf[_rawPos..].IndexOf((byte)'\n');
                        if (nl < 0) { Guard(buf.Length - _rawPos); return; }
                        var empty = nl == 0 || (nl == 1 && buf[_rawPos] == (byte)'\r');
                        _rawPos += nl + 1;
                        if (empty)
                        {
                            IsComplete = true;
                            ExcessBytes += buf.Length - _rawPos;
                        }
                        break;
                    }
            }
        }
    }

    private void Guard(int pending)
    {
        if (pending > 4096) throw new HttpResponseFormatException("Chunk header line too long.");
    }

    private static string Truncate(string s) => s.Length > 80 ? s[..80] : s;
}
