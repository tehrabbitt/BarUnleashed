// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using System.Text;
using BarUnleashed.Ble.Http;

namespace BarUnleashed.Ble.Tests;

public class TunnelTests
{
    private static readonly BleHttpTunnelOptions Fast = new()
    {
        RequestTimeout = TimeSpan.FromMilliseconds(400),
        ResetPollInterval = TimeSpan.FromMilliseconds(10),
        ResetSettleDelay = TimeSpan.Zero,
        CloseDetectInterval = TimeSpan.FromMilliseconds(50),
        ReadyTimeout = TimeSpan.FromMilliseconds(300),
        PreviousCloseWait = TimeSpan.FromMilliseconds(100),
    };

    private static async Task<(ScriptedGattLink link, BleHttpTunnel tunnel, HttpClient http)> CreateAsync(int mtu = 240, BleHttpTunnelOptions? options = null)
    {
        var link = new ScriptedGattLink(mtu);
        await link.ConnectAsync(default);
        var tunnel = new BleHttpTunnel(link, options ?? Fast);
        await tunnel.AttachAsync();
        var http = new HttpClient(new BleHttpHandler(tunnel)) { BaseAddress = new Uri("http://ble-bar.invalid/") };
        return (link, tunnel, http);
    }

    public static IEnumerable<object[]> Mtus() => new[] { 23, 24, 27, 50, 100, 185, 200, 239, 240, 247, 517 }.Select(m => new object[] { m });

    [Theory]
    [MemberData(nameof(Mtus))]
    public async Task Request_and_response_at_every_mtu(int mtu)
    {
        var (link, _, http) = await CreateAsync(mtu);
        var body = new string('b', 700);
        link.Responder = (req, _) => ScriptedGattLink.Ok("{\"echo\":" + req.Length + ",\"pad\":\"" + new string('x', 900) + "\"}");
        using var resp = await http.PostAsync("/api/storage/write?path=/ext/" + new string('p', 80), new StringContent(body));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.Contains("\"echo\":" + link.Requests[0].Length, text);
        var max = Math.Min(237, mtu - 3);
        Assert.All(link.WriteSizes, s => Assert.InRange(s, 1, max));
        Assert.All(link.WriteSizes.Take(link.WriteSizes.Count - 1), s => Assert.Equal(max, s));
        Assert.EndsWith(body, link.Requests[0]);
    }

    [Fact]
    public async Task Response_split_at_every_boundary_and_coalesced()
    {
        var (link, _, http) = await CreateAsync();
        var raw = ScriptedGattLink.Ok("{\"value\":\"42\"}");
        link.Responder = (_, _) => raw;
        for (var cut = 0; cut <= raw.Length; cut++)
        {
            var c = cut;
            link.ChunkPattern = len => c == 0 ? [len] : [c, len];
            Assert.Equal("{\"value\":\"42\"}", await http.GetStringAsync("/api/display/brightness"));
        }
        link.ChunkPattern = _ => [1];
        Assert.Equal("{\"value\":\"42\"}", await http.GetStringAsync("/api/display/brightness"));
        Assert.Equal(0, link.ResetWrites);
    }

    [Fact]
    public async Task Session_counter_in_step_needs_no_reset()
    {
        var (link, tunnel, http) = await CreateAsync();
        for (var i = 1; i <= 4; i++)
        {
            await http.GetStringAsync("/api/version");
            Assert.Equal((uint)i, tunnel.LocalCount);
            for (var w = 0; w < 50 && link.Counter != i; w++) await Task.Delay(5);
            Assert.Equal((uint)i, link.Counter);
        }
        Assert.Equal(0, link.ResetWrites);
        Assert.Equal(4, link.CounterReads);
    }

    [Fact]
    public async Task Device_counter_ahead_triggers_reset()
    {
        var (link, tunnel, http) = await CreateAsync();
        link.Counter = 7;
        await http.GetStringAsync("/api/version");
        Assert.Equal(1, link.ResetWrites);
        Assert.Equal(1, tunnel.ResetCount);
        Assert.Equal(1u, tunnel.LocalCount);
        await http.GetStringAsync("/api/version");
        Assert.Equal(1, link.ResetWrites);
    }

    [Fact]
    public async Task Device_counter_stuck_behind_triggers_reset_after_wait()
    {
        var (link, tunnel, http) = await CreateAsync();
        await http.GetStringAsync("/api/version");
        await http.GetStringAsync("/api/version");
        link.BumpCounterAfterResponse = false;
        link.Counter = 0;
        var sw = Stopwatch.StartNew();
        await http.GetStringAsync("/api/version");
        Assert.True(sw.Elapsed >= Fast.PreviousCloseWait);
        Assert.Equal(1, link.ResetWrites);
        Assert.Equal(1u, tunnel.LocalCount);
    }

    [Fact]
    public async Task Late_close_is_awaited_without_reset()
    {
        var (link, tunnel, http) = await CreateAsync(options: new BleHttpTunnelOptions
        {
            ResetPollInterval = TimeSpan.FromMilliseconds(10),
            PreviousCloseWait = TimeSpan.FromSeconds(2),
        });
        link.BumpCounterAfterResponse = false;
        await http.GetStringAsync("/api/version");
        _ = Task.Delay(150).ContinueWith(_ => link.Counter = 1);
        var sw = Stopwatch.StartNew();
        await http.GetStringAsync("/api/version");
        Assert.InRange(sw.ElapsedMilliseconds, 100, 1900);
        Assert.Equal(0, link.ResetWrites);
        Assert.Equal(2u, tunnel.LocalCount);
    }

    [Fact]
    public async Task Timeout_resets_and_retries_once()
    {
        var (link, tunnel, http) = await CreateAsync();
        link.Responder = (_, n) => n == 1 ? null : ScriptedGattLink.Ok("{}");
        Assert.Equal("{}", await http.GetStringAsync("/api/status"));
        Assert.Equal(2, link.Requests.Count);
        Assert.Equal(1, link.ResetWrites);
        Assert.Equal(1, tunnel.ResetCount);
    }

    [Fact]
    public async Task Second_timeout_fails_with_ble_timeout()
    {
        var (link, _, http) = await CreateAsync();
        link.Responder = (_, _) => null;
        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("/api/status"));
        Assert.Equal(BleErrorKind.Timeout, Assert.IsType<BleTransportException>(ex.InnerException).Kind);
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(700), sw.Elapsed.ToString());
        Assert.Equal(2, link.Requests.Count);
    }

    [Fact]
    public async Task No_retry_when_disabled()
    {
        var (link, _, http) = await CreateAsync(options: new BleHttpTunnelOptions
        {
            RequestTimeout = TimeSpan.FromMilliseconds(200),
            ResetPollInterval = TimeSpan.FromMilliseconds(10),
            ResetSettleDelay = TimeSpan.Zero,
            RetryOnce = false,
        });
        link.Responder = (_, _) => null;
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("/api/status"));
        Assert.Single(link.Requests);
    }

    [Fact]
    public async Task Partial_post_is_not_retried_when_non_idempotent_retry_is_off()
    {
        var (link, _, http) = await CreateAsync(options: new BleHttpTunnelOptions
        {
            RequestTimeout = TimeSpan.FromMilliseconds(200),
            ResetPollInterval = TimeSpan.FromMilliseconds(10),
            ResetSettleDelay = TimeSpan.Zero,
            RetryNonIdempotent = false,
        });
        link.Responder = (_, _) => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 50\r\n\r\nabc");
        await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync("/api/busy/snapshot", null));
        Assert.Single(link.Requests);
    }

    [Fact]
    public async Task Garbage_response_resets_and_retries()
    {
        var (link, _, http) = await CreateAsync();
        link.Responder = (_, n) => n == 1 ? Encoding.ASCII.GetBytes("garbage\r\n\r\n") : ScriptedGattLink.Ok("{\"ok\":1}");
        Assert.Equal("{\"ok\":1}", await http.GetStringAsync("/api/name"));
        Assert.Equal(1, link.ResetWrites);
    }

    [Fact]
    public async Task Cancellation_marks_session_dirty_and_stale_bytes_are_dropped()
    {
        var (link, _, http) = await CreateAsync();
        link.ResponseDelay = TimeSpan.FromMilliseconds(150);
        link.Responder = (_, n) => ScriptedGattLink.Ok(n == 1 ? "{\"first\":true}" : "{\"second\":true}");
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.GetStringAsync("/api/a", cts.Token));
        await Task.Delay(250);
        link.ResponseDelay = TimeSpan.Zero;
        Assert.Equal("{\"second\":true}", await http.GetStringAsync("/api/b"));
        Assert.Equal(1, link.ResetWrites);
    }

    [Fact]
    public async Task Stray_bytes_before_a_request_are_discarded()
    {
        var (link, tunnel, http) = await CreateAsync();
        await link.SendAsync(Encoding.ASCII.GetBytes("Content-Length: 3\r\n\r\nold"));
        await Task.Delay(20);
        Assert.Equal("{}", await Task.Run(() => { link.Responder = (_, _) => ScriptedGattLink.Ok("{}"); return http.GetStringAsync("/api/x"); }));
    }

    [Fact]
    public async Task Excess_bytes_cause_reset_before_next_request()
    {
        var (link, _, http) = await CreateAsync();
        link.Responder = (_, n) => n == 1
            ? Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nokEXTRA")
            : ScriptedGattLink.Ok("{}");
        Assert.Equal("ok", await http.GetStringAsync("/api/one"));
        Assert.Equal(0, link.ResetWrites);
        Assert.Equal("{}", await http.GetStringAsync("/api/two"));
        Assert.Equal(1, link.ResetWrites);
    }

    [Fact]
    public async Task Requests_are_serialised_in_arrival_order()
    {
        var (link, _, http) = await CreateAsync();
        link.ResponseDelay = TimeSpan.FromMilliseconds(20);
        link.Responder = (req, _) => ScriptedGattLink.Ok("{\"path\":\"" + req.Split(' ')[1] + "\"}");
        var tasks = new List<Task<string>>();
        for (var i = 0; i < 6; i++)
        {
            tasks.Add(http.GetStringAsync("/api/item/" + i));
            await Task.Delay(2);
        }
        var results = await Task.WhenAll(tasks);
        for (var i = 0; i < 6; i++) Assert.Contains("/api/item/" + i, results[i]);
        Assert.Equal(0, link.Overlaps);
        Assert.Equal(Enumerable.Range(0, 6).Select(i => "/api/item/" + i), link.Requests.Select(r => r.Split(' ')[1]));
    }

    [Fact]
    public async Task Wifi_connect_waits_beyond_timeout()
    {
        var (link, _, http) = await CreateAsync();
        link.ResponseDelay = TimeSpan.FromMilliseconds(900);
        using var resp = await http.PostAsync("/api/wifi/connect", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Single(link.Requests);
    }

    [Fact]
    public async Task No_timeout_option_on_request()
    {
        var (link, _, http) = await CreateAsync();
        link.ResponseDelay = TimeSpan.FromMilliseconds(800);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/slow");
        req.Options.Set(BleHttpHandler.NoTimeoutOption, true);
        using var resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Firmware_upload_and_oversized_requests_are_refused()
    {
        var (link, _, http) = await CreateAsync(options: new BleHttpTunnelOptions { MaxRequestBytes = 1000 });
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync("/api/update", new ByteArrayContent(new byte[10])));
        Assert.Equal(BleErrorKind.UnsupportedOverBle, Assert.IsType<BleTransportException>(ex.InnerException).Kind);
        var ex2 = await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync("/api/assets/upload", new ByteArrayContent(new byte[5000])));
        Assert.Equal(BleErrorKind.TooLarge, Assert.IsType<BleTransportException>(ex2.InnerException).Kind);
        Assert.Empty(link.Requests);
    }

    [Fact]
    public async Task Link_loss_during_request_fails_fast()
    {
        var (link, _, http) = await CreateAsync(options: new BleHttpTunnelOptions { RequestTimeout = TimeSpan.FromSeconds(5), ReadyTimeout = TimeSpan.FromMilliseconds(200) });
        link.Responder = (_, _) => null;
        var t = http.GetStringAsync("/api/status");
        await Task.Delay(100);
        link.Drop();
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => t.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(BleErrorKind.LinkLost, Assert.IsType<BleTransportException>(ex.InnerException).Kind);
        var ex2 = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync("/api/status"));
        Assert.Equal(BleErrorKind.NotConnected, Assert.IsType<BleTransportException>(ex2.InnerException).Kind);
    }

    [Fact]
    public async Task Request_waits_for_reconnect()
    {
        var (link, tunnel, http) = await CreateAsync(options: new BleHttpTunnelOptions { ReadyTimeout = TimeSpan.FromSeconds(3) });
        link.Drop();
        var t = http.GetStringAsync("/api/version");
        await Task.Delay(100);
        Assert.False(t.IsCompleted);
        await link.ConnectAsync(default);
        await tunnel.AttachAsync();
        Assert.Contains("ok", await t.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task Chunked_and_close_delimited_responses()
    {
        var (link, _, http) = await CreateAsync();
        link.Responder = (_, _) => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n3\r\nabc\r\n0\r\n\r\n");
        Assert.Equal("abc", await http.GetStringAsync("/api/c"));
        link.Responder = (_, _) => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n\r\nuntil close");
        Assert.Equal("until close", await http.GetStringAsync("/api/d"));
    }

    [Fact]
    public async Task Upload_progress_is_reported()
    {
        var (link, tunnel, http) = await CreateAsync(mtu: 100);
        var reports = new List<BleTransferProgress>();
        var progress = new SyncProgress(reports.Add);
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/assets/upload?app_id=x&file=a.png") { Content = new ByteArrayContent(new byte[2000]) };
        req.Options.Set(BleHttpHandler.ProgressOption, progress);
        var events = 0;
        tunnel.TransferProgress += (_, _) => Interlocked.Increment(ref events);
        using var resp = await http.SendAsync(req);
        var sends = reports.Where(r => r.BytesReceived == 0).ToList();
        Assert.True(sends.Count >= 2000 / 97);
        Assert.Equal(sends.Select(r => r.BytesSent).OrderBy(x => x), sends.Select(r => r.BytesSent));
        Assert.Equal(sends[^1].TotalBytes, sends[^1].BytesSent);
        Assert.True(reports[^1].BytesReceived > 0);
        Assert.Equal(reports.Count, events);
    }

    [Fact]
    public async Task Mtu_change_mid_session_is_used_for_next_writes()
    {
        var (link, _, http) = await CreateAsync(mtu: 23);
        await http.GetStringAsync("/api/version");
        Assert.All(link.WriteSizes, s => Assert.True(s <= 20));
        link.WriteSizes.Clear();
        link.ChangeMtu(240);
        await http.GetStringAsync("/api/version?" + new string('q', 300));
        Assert.Contains(237, link.WriteSizes);
    }

    [Fact]
    public async Task Response_headers_are_mapped()
    {
        var (link, _, http) = await CreateAsync();
        link.Responder = (_, _) => Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nAccess-Control-Allow-Origin: *\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: 17\r\n\r\n{\"error\":\"oops\"}\n");
        using var resp = await http.GetAsync("/api/bad");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/json", resp.Content.Headers.ContentType?.MediaType);
        Assert.Equal(17, resp.Content.Headers.ContentLength);
        Assert.True(resp.Headers.ConnectionClose);
        Assert.Equal("Bad Request", resp.ReasonPhrase);
    }

    private sealed class SyncProgress(Action<BleTransferProgress> action) : IProgress<BleTransferProgress>
    {
        public void Report(BleTransferProgress value) => action(value);
    }
}
