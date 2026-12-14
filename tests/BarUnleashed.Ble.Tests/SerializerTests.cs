// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net.Http.Headers;
using System.Text;
using BarUnleashed.Ble.Http;

namespace BarUnleashed.Ble.Tests;

public class SerializerTests
{
    private static string Text(byte[] b) => Encoding.Latin1.GetString(b);

    [Fact]
    public void Get_has_host_connection_close_and_no_length()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "http://ble-020000000003.invalid/api/status/device");
        var t = Text(HttpRequestSerializer.Serialize(req, []));
        Assert.StartsWith("GET /api/status/device HTTP/1.1\r\nHost: ble-020000000003.invalid\r\n", t);
        Assert.Contains("Connection: close\r\n", t);
        Assert.DoesNotContain("Content-Length", t);
        Assert.EndsWith("\r\n\r\n", t);
    }

    [Fact]
    public async Task Post_with_body_has_type_and_length()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://h/api/name") { Content = new StringContent("{\"name\":\"Desk\"}", Encoding.UTF8, "application/json") };
        var t = Text(await HttpRequestSerializer.SerializeAsync(req));
        Assert.Contains("Content-Type: application/json; charset=utf-8\r\n", t);
        Assert.Contains("Content-Length: 15\r\n", t);
        Assert.EndsWith("\r\n\r\n{\"name\":\"Desk\"}", t);
    }

    [Fact]
    public void Post_without_body_sends_zero_length()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://h/api/display/brightness?value=42");
        var t = Text(HttpRequestSerializer.Serialize(req, []));
        Assert.StartsWith("POST /api/display/brightness?value=42 HTTP/1.1\r\n", t);
        Assert.Contains("Content-Length: 0\r\n", t);
    }

    [Fact]
    public void Token_expect_and_hop_headers_are_dropped()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "http://h:8080/api/version");
        req.Headers.TryAddWithoutValidation("X-API-Token", "secret");
        req.Headers.ExpectContinue = true;
        req.Headers.ConnectionClose = false;
        req.Headers.TransferEncodingChunked = true;
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var t = Text(HttpRequestSerializer.Serialize(req, []));
        Assert.DoesNotContain("secret", t);
        Assert.DoesNotContain("Expect", t);
        Assert.DoesNotContain("chunked", t);
        Assert.Contains("Host: h:8080\r\n", t);
        Assert.Contains("Accept: application/json\r\n", t);
        Assert.Single(t.Split("Connection:").Skip(1));
    }

    [Fact]
    public void Escaped_query_is_preserved()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "http://h/api/storage/list?path=%2Fext%2Fmy%20dir");
        Assert.StartsWith("GET /api/storage/list?path=%2Fext%2Fmy%20dir HTTP/1.1", Text(HttpRequestSerializer.Serialize(req, [])));
    }

    [Fact]
    public void Relative_uri_uses_default_host()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri("api/version", UriKind.Relative));
        var t = Text(HttpRequestSerializer.Serialize(req, []));
        Assert.StartsWith("GET /api/version HTTP/1.1\r\nHost: busybar\r\n", t);
    }

    [Fact]
    public void Header_injection_is_rejected()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "http://h/");
        req.Headers.TryAddWithoutValidation("X-Test", "a\r\nInjected: 1");
        Assert.ThrowsAny<Exception>(() => HttpRequestSerializer.Serialize(req, []));
    }

    [Fact]
    public async Task Binary_body_is_copied_verbatim()
    {
        var body = Enumerable.Range(0, 600).Select(i => (byte)i).ToArray();
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://h/api/storage/write?path=/ext/a.bin") { Content = new ByteArrayContent(body) };
        var bytes = await HttpRequestSerializer.SerializeAsync(req);
        Assert.Equal(body, bytes[^600..]);
        Assert.Contains("Content-Length: 600\r\n", Text(bytes));
    }
}
