// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Text;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Tests;

public class HeaderTests
{
    [Fact]
    public async Task Token_header_is_sent_only_when_a_token_is_set()
    {
        var (client, handler) = TestClient.Create(token: "FakeToken0000");
        await client.Name.GetAsync();
        Assert.Equal("FakeToken0000", handler.Last.Header("X-API-Token"));

        client.ApiToken = null;
        await client.Name.GetAsync();
        Assert.False(handler.Last.HasHeader("X-API-Token"));

        client.ApiToken = "";
        await client.Name.GetAsync();
        Assert.False(handler.Last.HasHeader("X-API-Token"));
    }

    [Fact]
    public async Task Sem_ver_header_only_when_configured()
    {
        var (client, handler) = TestClient.Create(options: TestClient.FastOptions with { ApiSemVer = "29.1.0" });
        await client.System.GetPowerAsync();
        Assert.Equal("29.1.0", handler.Last.Header("X-API-Sem-Ver"));
    }

    [Fact]
    public async Task Requests_do_not_ask_for_100_continue()
    {
        var (client, handler) = TestClient.Create();
        await client.Name.SetAsync("Desk");
        Assert.False(handler.Last.ExpectContinue ?? false);
    }

    [Fact]
    public void State_stream_uri_carries_token_and_version_in_query()
    {
        var (client, _) = TestClient.Create(token: "FakeToken0000", options: TestClient.FastOptions with { ApiSemVer = "29.1.0" });
        var uri = client.System.GetStateStreamUri();
        Assert.Equal("ws://10.0.4.20/api/status/ws?x-api-token=FakeToken0000&x-api-sem-ver=29.1.0", uri.AbsoluteUri);
    }

    [Fact]
    public void State_stream_uri_without_token_for_usb()
    {
        var (client, _) = TestClient.Create();
        Assert.Equal("ws://10.0.4.20/api/status/ws", client.System.GetStateStreamUri().AbsoluteUri);
    }

    [Fact]
    public async Task Base_uri_with_port_and_prefix_is_respected()
    {
        var handler = new FakeHandler();
        var client = new BusyBarClient(new HttpClient(handler), new Uri("http://127.0.0.1:8080/bar/"), null, TestClient.FastOptions);
        await client.System.GetVersionAsync();
        Assert.Equal("http://127.0.0.1:8080/bar/api/version", handler.Last.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task Min_request_interval_spaces_requests()
    {
        var (client, _) = TestClient.Create(options: TestClient.FastOptions with { MinRequestInterval = TimeSpan.FromMilliseconds(120) });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await client.Name.GetAsync();
        await client.Name.GetAsync();
        await client.Name.GetAsync();
        Assert.True(sw.ElapsedMilliseconds >= 220, $"elapsed {sw.ElapsedMilliseconds} ms");
    }
}

public class ErrorMappingTests
{
    [Fact]
    public async Task Error_body_maps_to_api_exception_with_text_and_code()
    {
        var (client, handler) = TestClient.Create();
        handler.On("POST", "/api/update/install", 503, "{\"error\":\"Battery level too low\",\"error_code\":\"battery_low\"}");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Update.InstallAsync("1.0.0"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal("Battery level too low", ex.Error);
        Assert.Equal("battery_low", ex.ErrorCode);
        Assert.Equal("/api/update/install", ex.Path);
        Assert.Equal("POST", ex.Method);
    }

    [Fact]
    public async Task Name_validation_text_is_exposed()
    {
        var (client, handler) = TestClient.Create();
        handler.On("POST", "/api/name", 400, "{\"error\":\"Name is too long\"}");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Name.SetAsync(new string('x', 25)));
        Assert.True(ex.ErrorIs("Name is too long"));
        Assert.False(ex.LooksLikeUnsupportedEndpoint);
    }

    [Fact]
    public async Task Forbidden_maps_to_specific_exception()
    {
        var (client, handler) = TestClient.Create(token: "WrongToken00");
        handler.On("GET", "/api/name", 403, "{\"error\":\"Forbidden\"}");
        var ex = await Assert.ThrowsAsync<BusyBarForbiddenException>(() => client.Name.GetAsync());
        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
    }

    [Fact]
    public async Task Incompatible_version_405_maps_to_specific_exception()
    {
        var (client, handler) = TestClient.Create(options: TestClient.FastOptions with { ApiSemVer = "28.0.0" });
        handler.On("GET", "/api/name", 405, "{\"error\":\"Incompatible API version\"}");
        await Assert.ThrowsAsync<BusyBarIncompatibleVersionException>(() => client.Name.GetAsync());
    }

    [Fact]
    public async Task Plain_405_stays_generic()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/name", 405, "{\"error\":\"Method Not Allowed\"}");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Name.GetAsync());
        Assert.IsNotType<BusyBarIncompatibleVersionException>(ex);
    }

    [Fact]
    public async Task Overload_508_is_retried_then_succeeds()
    {
        var (client, handler) = TestClient.Create();
        handler.Sequence("GET", "/api/name",
            () => FakeHandler.Response(508, "{\"error\":\"Resource Limit Reached\"}"),
            () => FakeHandler.Response(200, "{\"name\":\"Desk\"}"));
        Assert.Equal("Desk", await client.Name.GetAsync());
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Overload_508_gives_up_after_retries()
    {
        var (client, handler) = TestClient.Create(options: TestClient.FastOptions with { OverloadRetryCount = 2 });
        handler.On("GET", "/api/name", 508, "{\"error\":\"Resource Limit Reached\"}");
        var ex = await Assert.ThrowsAsync<BusyBarResourceLimitException>(() => client.Name.GetAsync());
        Assert.True(ex.IsOverload);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Storage_508_is_not_retried_and_not_overload()
    {
        var (client, handler) = TestClient.Create();
        handler.On("POST", "/api/storage/mkdir", 508, "{\"error\":\"Storage error\"}");
        var ex = await Assert.ThrowsAsync<BusyBarResourceLimitException>(() => client.Storage.MakeDirectoryAsync("/ext/user_assets/x"));
        Assert.False(ex.IsOverload);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Uploads_are_never_retried_on_overload()
    {
        var (client, handler) = TestClient.Create();
        handler.On("POST", "/api/assets/upload", 508, "{\"error\":\"Resource Limit Reached\"}");
        await Assert.ThrowsAsync<BusyBarResourceLimitException>(() => client.Assets.UploadAsync("a", "b.png", new MemoryStream(new byte[4]), 4));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Non_json_error_body_becomes_error_text()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/name", 500, "internal failure", "text/plain");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Name.GetAsync());
        Assert.Equal("internal failure", ex.Error);
        Assert.Null(ex.ErrorCode);
    }

    [Fact]
    public async Task Unknown_path_400_looks_unsupported()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/apps/queue", 400, "{\"error\":\"Bad Request\"}");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Apps.GetQueueAsync());
        Assert.True(ex.LooksLikeUnsupportedEndpoint);
    }

    [Fact]
    public async Task Ble_503_is_reported_as_error_state()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/ble/status", 503, "{\"error\":\"internal error\"}");
        var s = await client.Ble.GetStatusAsync();
        Assert.Equal(BleState.Error, s.Status);
    }

    [Fact]
    public async Task Audio_stop_410_returns_false()
    {
        var (client, handler) = TestClient.Create();
        handler.On("DELETE", "/api/audio/play", 410, "{\"error\":\"No audio is playing\"}");
        Assert.False(await client.Audio.StopAsync());
    }

    [Fact]
    public async Task Apps_running_404_returns_null()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/apps/running", 404, "{\"error\":\"App is not running\"}");
        Assert.Null(await client.Apps.GetRunningAsync());
    }

    [Fact]
    public async Task Connection_failure_maps_to_connection_exception()
    {
        var handler = new ThrowingHandler(new HttpRequestException("refused"));
        var client = new BusyBarClient(new HttpClient(handler), TestClient.Base, null, TestClient.FastOptions);
        await Assert.ThrowsAsync<BusyBarConnectionException>(() => client.Name.GetAsync());
    }

    [Fact]
    public async Task Request_timeout_maps_to_timeout_exception()
    {
        var client = new BusyBarClient(new HttpClient(new HangingHandler()), TestClient.Base, null,
            TestClient.FastOptions with { RequestTimeout = TimeSpan.FromMilliseconds(100) });
        await Assert.ThrowsAsync<BusyBarTimeoutException>(() => client.Name.GetAsync());
    }

    [Fact]
    public async Task Caller_cancellation_is_not_a_timeout()
    {
        var client = new BusyBarClient(new HttpClient(new HangingHandler()), TestClient.Base, null, TestClient.FastOptions);
        using var cts = new CancellationTokenSource(100);
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Name.GetAsync(cts.Token));
        Assert.IsNotType<BusyBarTimeoutException>(ex);
    }

    [Fact]
    public async Task Client_side_argument_validation()
    {
        var (client, handler) = TestClient.Create();
        await Assert.ThrowsAsync<ArgumentException>(() => client.Access.SetAsync(AccessMode.Key, "a!"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Storage.ListAsync("/etc"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Storage.ListAsync("/ext/../x"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Audio.SetVolumeAsync(101));
        Assert.Empty(handler.Requests);
    }

    private sealed class ThrowingHandler(Exception ex) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw ex;
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}

public class UploadFramingTests
{
    [Fact]
    public async Task Upload_sets_content_length_octet_stream_and_no_chunking()
    {
        var (client, handler) = TestClient.Create();
        var data = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        await client.Storage.WriteAsync("/ext/user_assets/f.bin", new MemoryStream(data), data.Length);
        var r = handler.Last;
        Assert.Equal(1000, r.ContentLength);
        Assert.Equal("application/octet-stream", r.ContentType);
        Assert.False(r.Chunked ?? false);
        Assert.False(r.ExpectContinue ?? false);
        Assert.Equal(data, r.Body);
    }

    [Fact]
    public async Task Upload_reports_progress_up_to_length()
    {
        var (client, _) = TestClient.Create(options: TestClient.FastOptions with { UploadBufferSize = 1024 });
        var reports = new List<long>();
        var progress = new SyncProgress(reports);
        await client.Assets.UploadAsync("my_app", "x.png", new MemoryStream(new byte[5000]), 5000, progress);
        Assert.Equal(5000, reports[^1]);
        Assert.True(reports.Count >= 5);
        Assert.Equal(reports.OrderBy(x => x), reports);
    }

    [Fact]
    public async Task Upload_sends_only_declared_length()
    {
        var (client, handler) = TestClient.Create();
        await client.Apps.StageAsync(new MemoryStream(new byte[100]), 60);
        Assert.Equal(60, handler.Last.Body!.Length);
    }

    [Fact]
    public async Task Upload_rejects_short_seekable_stream()
    {
        var (client, _) = TestClient.Create();
        await Assert.ThrowsAsync<ArgumentException>(() => client.Apps.StageAsync(new MemoryStream(new byte[10]), 20));
    }

    [Fact]
    public async Task Upload_rejects_oversize()
    {
        var (client, _) = TestClient.Create(options: TestClient.FastOptions with { MaxUploadBytes = 10 });
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Update.UploadAsync(new MemoryStream(new byte[11]), 11));
    }

    [Fact]
    public async Task Firmware_upload_accepted_message_is_returned()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("POST", "/api/update", "{\"result\":\"OK\",\"message\":\"Update accepted. System will reboot.\"}");
        var r = await client.Update.UploadAsync(new MemoryStream(new byte[64]), 64);
        Assert.Equal(FirmwareUploadOutcome.Accepted, r.Outcome);
        Assert.Equal("Update accepted. System will reboot.", r.Message);
        Assert.Equal(64, r.BytesSent);
    }

    [Fact]
    public async Task Firmware_upload_connection_drop_after_full_body_is_probable_success()
    {
        var client = new BusyBarClient(new HttpClient(new DropAfterBodyHandler()), TestClient.Base, null, TestClient.FastOptions);
        var r = await client.Update.UploadAsync(new MemoryStream(new byte[64]), 64);
        Assert.Equal(FirmwareUploadOutcome.ProbablyAccepted, r.Outcome);
    }

    [Fact]
    public async Task Firmware_upload_rejection_is_an_error()
    {
        var (client, handler) = TestClient.Create();
        handler.On("POST", "/api/update", 400, "{\"error\":\"Update not allowed: Battery level too low\"}");
        var ex = await Assert.ThrowsAsync<BusyBarApiException>(() => client.Update.UploadAsync(new MemoryStream(new byte[64]), 64));
        Assert.StartsWith("Update not allowed", ex.Error);
    }

    [Fact]
    public async Task Real_socket_upload_has_content_length_and_no_transfer_encoding()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync();
            var stream = socket.GetStream();
            var buffer = new MemoryStream();
            var chunk = new byte[4096];
            string head;
            while (true)
            {
                var n = await stream.ReadAsync(chunk);
                buffer.Write(chunk, 0, n);
                var text = Encoding.ASCII.GetString(buffer.ToArray());
                var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end >= 0)
                {
                    head = text[..end];
                    var len = int.Parse(head.Split("\r\n").First(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1].Trim());
                    while (buffer.Length < end + 4 + len)
                    {
                        n = await stream.ReadAsync(chunk);
                        if (n == 0) break;
                        buffer.Write(chunk, 0, n);
                    }
                    break;
                }
            }
            var ok = "{\"result\":\"OK\"}\n";
            var resp = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {ok.Length}\r\nConnection: close\r\n\r\n{ok}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
            return (head, buffer.Length - head.Length - 4);
        });

        using var http = new HttpClient();
        var client = new BusyBarClient(http, new Uri($"http://127.0.0.1:{port}/"), null, TestClient.FastOptions);
        await client.Storage.WriteAsync("/ext/user_assets/big.bin", new MemoryStream(new byte[50_000]), 50_000);
        var (headers, bodyLength) = await serverTask;

        Assert.StartsWith("POST /api/storage/write?path=%2Fext%2Fuser_assets%2Fbig.bin HTTP/1.1", headers);
        Assert.Contains("Content-Length: 50000", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Transfer-Encoding", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Expect:", headers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("X-API-Token", headers, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(50_000, bodyLength);
    }

    private sealed class SyncProgress(List<long> sink) : IProgress<long>
    {
        public void Report(long value) => sink.Add(value);
    }

    private sealed class DropAfterBodyHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await request.Content!.CopyToAsync(Stream.Null, cancellationToken);
            throw new HttpRequestException("The response ended prematurely.");
        }
    }
}
