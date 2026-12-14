// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using BarUnleashed.Ble.Http;

namespace BarUnleashed.Ble.Tests;

public class ParserTests
{
    private const string Simple = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 15\r\n\r\n{\"result\":\"OK\"}";
    private const string Chunked = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n7;ext=1\r\n, world\r\n0\r\nX-Trailer: a\r\n\r\n";

    private static ParsedHttpResponse ParseSplit(string raw, IEnumerable<int> cuts)
    {
        var bytes = Encoding.Latin1.GetBytes(raw);
        var p = new HttpResponseParser();
        var last = 0;
        foreach (var c in cuts.Append(bytes.Length))
        {
            p.Feed(bytes.AsSpan(last, c - last));
            last = c;
        }
        Assert.True(p.IsComplete);
        Assert.Equal(0, p.ExcessBytes);
        return p.GetResponse();
    }

    [Fact]
    public void Content_length_split_at_every_boundary()
    {
        for (var i = 0; i <= Simple.Length; i++)
        {
            var r = ParseSplit(Simple, [i]);
            Assert.Equal(200, r.StatusCode);
            Assert.Equal("{\"result\":\"OK\"}", Encoding.UTF8.GetString(r.Body));
        }
    }

    [Fact]
    public void Content_length_one_byte_at_a_time_and_two_cuts()
    {
        Assert.Equal(15, ParseSplit(Simple, Enumerable.Range(1, Simple.Length - 1)).Body.Length);
        for (var i = 0; i < Simple.Length; i += 3)
            for (var j = i; j <= Simple.Length; j += 5)
                Assert.Equal(15, ParseSplit(Simple, [i, j]).Body.Length);
    }

    [Fact]
    public void Chunked_split_at_every_boundary()
    {
        for (var i = 0; i <= Chunked.Length; i++)
        {
            var r = ParseSplit(Chunked, [i]);
            Assert.Equal("hello, world", Encoding.ASCII.GetString(r.Body));
        }
        Assert.Equal("hello, world", Encoding.ASCII.GetString(ParseSplit(Chunked, Enumerable.Range(1, Chunked.Length - 1)).Body));
    }

    [Fact]
    public void Close_delimited_needs_close()
    {
        var p = new HttpResponseParser();
        p.Feed(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n\r\nabc"));
        Assert.False(p.IsComplete);
        Assert.Equal(HttpBodyFraming.UntilClose, p.Framing);
        p.Feed("def"u8);
        p.CompleteAtClose();
        Assert.Equal("abcdef", Encoding.ASCII.GetString(p.GetResponse().Body));
    }

    [Fact]
    public void Close_before_end_fails()
    {
        var p = new HttpResponseParser();
        p.Feed(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nabc"));
        Assert.Throws<HttpResponseFormatException>(p.CompleteAtClose);
    }

    [Fact]
    public void Interim_continue_is_skipped()
    {
        var r = ParseSplit("HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 201 Created\r\nContent-Length: 1\r\n\r\nx", [10, 27]);
        Assert.Equal(201, r.StatusCode);
        Assert.Equal("Created", r.ReasonPhrase);
    }

    [Fact]
    public void Head_and_204_have_no_body()
    {
        var p = new HttpResponseParser(isHeadRequest: true);
        Assert.True(p.Feed(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 50\r\n\r\n")));
        Assert.Empty(p.GetResponse().Body);
        var q = new HttpResponseParser();
        Assert.True(q.Feed(Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\n\r\n")));
    }

    [Fact]
    public void Excess_bytes_are_counted()
    {
        var p = new HttpResponseParser();
        p.Feed(Encoding.ASCII.GetBytes(Simple + "HTTP/1.1"));
        Assert.True(p.IsComplete);
        Assert.Equal(8, p.ExcessBytes);
    }

    [Fact]
    public void Lf_only_line_endings_are_accepted()
    {
        var p = new HttpResponseParser();
        p.Feed(Encoding.ASCII.GetBytes("HTTP/1.0 404 Not Found\nContent-Length: 2\n\nno"));
        var r = p.GetResponse();
        Assert.Equal(404, r.StatusCode);
        Assert.Equal(new Version(1, 0), r.Version);
    }

    [Theory]
    [InlineData("HTTX/1.1 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 abc OK\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: -4\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nno colon here\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n")]
    public void Malformed_responses_throw(string raw)
    {
        var p = new HttpResponseParser();
        Assert.Throws<HttpResponseFormatException>(() => p.Feed(Encoding.ASCII.GetBytes(raw)));
    }

    [Fact]
    public void Header_limit_applies()
    {
        var p = new HttpResponseParser { MaxHeaderBytes = 64 };
        Assert.Throws<HttpResponseFormatException>(() => p.Feed(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nX: " + new string('a', 100))));
    }

    [Fact]
    public void Headers_and_reason_are_kept()
    {
        var r = ParseSplit("HTTP/1.1 503 Service Unavailable\r\nX-A: 1\r\nConnection: close\r\nContent-Length: 0\r\n\r\n", []);
        Assert.Equal("Service Unavailable", r.ReasonPhrase);
        Assert.Contains(r.Headers, h => h.Key == "X-A" && h.Value == "1");
    }
}
