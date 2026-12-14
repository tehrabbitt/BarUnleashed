// SPDX-License-Identifier: GPL-3.0-or-later
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Google.Protobuf;

namespace BarUnleashed.Simulator;

public static class SelfTest
{
    static int _pass, _fail;

    static void Check(string name, bool ok, string? detail = null)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(ok || detail == null ? "" : " :: " + detail)}");
    }

    static async Task Step(string name, Func<Task> body)
    {
        try { await body(); }
        catch (Exception ex) { Check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static async Task<int> RunAsync(SimulatorOptions baseOptions)
    {
        var options = new SimulatorOptions
        {
            Urls = "http://127.0.0.1:0",
            RebootDuration = TimeSpan.FromMilliseconds(800),
            UpdateSpeedFactor = 5,
        };
        await using (var host = await SimulatorHost.StartAsync(options))
        {
            Console.WriteLine($"selftest: simulator on {host.Url}");
            using var http = new HttpClient { BaseAddress = new Uri(host.Url), Timeout = TimeSpan.FromSeconds(20) };
            await Step("basics", () => Basics(http, host));
            await Step("auth", () => AuthChecks(http, host));
            await Step("timer", () => TimerChecks(http, host));
            await Step("storage", () => StorageChecks(http));
            await Step("draw", () => DrawChecks(http, host));
            await Step("wifi", () => WifiChecks(http));
            await Step("apps", () => AppsChecks(http));
            await Step("websocket", () => WebSocketChecks(host));
            await Step("update", () => UpdateChecks(http, host));
        }
        await Step("old-api", OldApiChecks);
        await Step("locked-wifi", LockedWifiChecks);
        Console.WriteLine($"selftest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static async Task<(HttpStatusCode code, JsonNode? json, string text)> Send(HttpClient http, HttpMethod method, string url, object? body = null, Action<HttpRequestMessage>? configure = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is JsonNode n) req.Content = new StringContent(n.ToJsonString(), Encoding.UTF8, "application/json");
        else if (body is byte[] bytes) req.Content = new ByteArrayContent(bytes);
        else if (body is HttpContent content) req.Content = content;
        configure?.Invoke(req);
        using var resp = await http.SendAsync(req);
        string text = await resp.Content.ReadAsStringAsync();
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (System.Text.Json.JsonException) { }
        return (resp.StatusCode, json, text);
    }

    static Task<(HttpStatusCode code, JsonNode? json, string text)> Get(HttpClient h, string url, Action<HttpRequestMessage>? cfg = null) => Send(h, HttpMethod.Get, url, null, cfg);

    static string? Err(JsonNode? j) => j?["error"]?.GetValue<string>();

    static async Task Basics(HttpClient http, SimulatorHost host)
    {
        var v = await Get(http, "/api/version");
        Check("GET /api/version", v.code == HttpStatusCode.OK && v.json?["api_semver"]?.GetValue<string>() == "29.1.0", v.text);
        var st = await Get(http, "/api/status");
        Check("GET /api/status", st.code == HttpStatusCode.OK && st.json?["device"]?["serial_number"]?.GetValue<string>() == "SIM0000000000001"
            && st.json?["power"]?["battery_charge"] != null, st.text);
        var unknown = await Get(http, "/api/nope");
        Check("unknown path gives 400 Bad Request", unknown.code == HttpStatusCode.BadRequest && Err(unknown.json) == "Bad Request", unknown.text);
        var wrong = await Send(http, HttpMethod.Delete, "/api/version");
        Check("wrong method gives 405", wrong.code == HttpStatusCode.MethodNotAllowed && Err(wrong.json) == "Method Not Allowed");
        var ver = await Get(http, "/api/name", r => r.Headers.Add("X-API-Sem-Ver", "28.0.0"));
        var verOk = await Get(http, "/api/name", r => r.Headers.Add("X-API-Sem-Ver", "29.0.5"));
        var verBad = await Get(http, "/api/name", r => r.Headers.Add("X-API-Sem-Ver", "abc"));
        Check("X-API-Sem-Ver major check", ver.code == HttpStatusCode.MethodNotAllowed && Err(ver.json) == "Incompatible API version"
            && verOk.code == HttpStatusCode.OK && verBad.code == HttpStatusCode.BadRequest);
        var trav = await Get(http, "/api/storage/read?path=/ext/%2E%2E/x");
        Check("path traversal gives 403", trav.code == HttpStatusCode.Forbidden);
        var empty = await Send(http, HttpMethod.Post, "/api/name", new JsonObject { ["name"] = "" });
        var extra = await Send(http, HttpMethod.Post, "/api/name", new JsonObject { ["name"] = "a", ["x"] = 1 });
        var tick = await Send(http, HttpMethod.Post, "/api/name", new JsonObject { ["name"] = "a`b" });
        var good = await Send(http, HttpMethod.Post, "/api/name", new JsonObject { ["name"] = "Desk Bar" });
        var name = await Get(http, "/api/name");
        Check("name validation and update", Err(empty.json) == "Name is empty" && Err(extra.json) == "Bad Request"
            && Err(tick.json) == "Name contains disallowed character" && good.text == "{\"result\":\"OK\"}\n"
            && name.json?["name"]?.GetValue<string>() == "Desk Bar");
        await Send(http, HttpMethod.Post, "/api/display/brightness?value=37");
        var bad = await Send(http, HttpMethod.Post, "/api/display/brightness?value=101");
        var b = await Get(http, "/api/display/brightness");
        Check("brightness string value", b.json?["value"]?.GetValue<string>() == "37" && bad.code == HttpStatusCode.BadRequest, b.text);
        await Send(http, HttpMethod.Post, "/api/time/timezone?timezone=Tokyo");
        var tz = await Get(http, "/api/time/timezone");
        var time = await Get(http, "/api/time");
        Check("timezone and local time", tz.json?["offset"]?.GetValue<string>() == "+09:00" && time.json?["timestamp"]?.GetValue<string>()?.EndsWith("+09:00") == true, time.text);
        var opt = await Send(http, HttpMethod.Options, "/api/busy/snapshot");
        var cors = await http.GetAsync("/api/version");
        Check("OPTIONS and CORS", opt.code == HttpStatusCode.OK && cors.Headers.TryGetValues("Access-Control-Allow-Origin", out var o) && o.First() == "*");
        var power = await Get(http, "/api/status/system");
        Check("status/system uptime format", power.json?["uptime"]?.GetValue<string>() is string u && System.Text.RegularExpressions.Regex.IsMatch(u, @"^\d{2}d \d{2,}h \d{2}m \d{2}s$"), power.text);
        var inp = await Send(http, HttpMethod.Post, "/api/input?key=ok");
        var inpBad = await Send(http, HttpMethod.Post, "/api/input?key=left");
        lock (host.State.Sync) Check("input injection log", inp.code == HttpStatusCode.OK && inpBad.code == HttpStatusCode.BadRequest && host.State.InputLog.Any(e => e.Key == "ok"));
    }

    static async Task AuthChecks(HttpClient http, SimulatorHost host)
    {
        var minted = await Send(http, HttpMethod.Post, "/api/access/tokens", new JsonObject { ["name"] = "selftest" });
        string token = minted.json?["token"]?.GetValue<string>() ?? "";
        string shortId = minted.json?["short_id"]?.GetValue<string>() ?? "";
        Check("mint token", token.Length == 32 && minted.json?["display_id"]?.GetValue<string>() == token[..8] + "…" + token[^6..], minted.text);
        var wrongUsb = await Get(http, "/api/name", r => r.Headers.Add("X-API-Token", "wrongtoken"));
        Check("usb: wrong token gives 403", wrongUsb.code == HttpStatusCode.Forbidden);
        lock (host.State.Sync) { host.State.Transport = "wifi"; host.State.AccessMode = "key"; host.State.AccessKey = "abcd1234"; }
        var noTok = await Get(http, "/api/name");
        var withKey = await Get(http, "/api/name", r => r.Headers.Add("X-API-Token", "abcd1234"));
        var withTok = await Get(http, "/api/name", r => r.Headers.Add("X-API-Token", token));
        var access = await Get(http, "/api/access");
        var mintViaToken = await Send(http, HttpMethod.Post, "/api/access/tokens", new JsonObject { ["name"] = "x" }, r => r.Headers.Add("X-API-Token", token));
        Check("wifi key mode decisions", noTok.code == HttpStatusCode.Forbidden && withKey.code == HttpStatusCode.OK && withTok.code == HttpStatusCode.OK
            && access.json?["mode"]?.GetValue<string>() == "key" && mintViaToken.code == HttpStatusCode.Forbidden);
        lock (host.State.Sync) host.State.AccessMode = "disabled";
        var disabled = await Get(http, "/api/name", r => r.Headers.Add("X-API-Token", "abcd1234"));
        var ver = await Get(http, "/api/version");
        lock (host.State.Sync) host.State.AccessMode = "enabled";
        var enabled = await Get(http, "/api/name");
        Check("wifi disabled and enabled modes", disabled.code == HttpStatusCode.Forbidden && ver.code == HttpStatusCode.OK && enabled.code == HttpStatusCode.OK);
        lock (host.State.Sync) { host.State.Transport = "usb"; host.State.AccessMode = "disabled"; }
        var list = await Get(http, "/api/access/tokens");
        var del = await Send(http, HttpMethod.Delete, "/api/access/tokens/" + shortId);
        var del404 = await Send(http, HttpMethod.Delete, "/api/access/tokens/" + shortId);
        Check("token list and revoke", list.json?["tokens"]?.AsArray().Count == 1 && list.text.Contains(token) == false
            && del.code == HttpStatusCode.OK && del404.code == HttpStatusCode.NotFound);
    }

    static long Now(SimulatorHost h) { lock (h.State.Sync) return h.State.NowMs; }

    static JsonObject Simple(long leftMs, long ts, bool paused = false) => new()
    {
        ["snapshot"] = new JsonObject
        {
            ["type"] = "SIMPLE",
            ["card_id"] = "11111111-2222-4333-8444-555555555555",
            ["is_paused"] = paused,
            ["time_left_ms"] = leftMs,
        },
        ["snapshot_timestamp_ms"] = ts,
    };

    static async Task TimerChecks(HttpClient http, SimulatorHost host)
    {
        long ts = Now(host);
        var put = await Send(http, HttpMethod.Put, "/api/busy/snapshot", Simple(2500, ts));
        var get = await Get(http, "/api/busy/snapshot");
        Check("start SIMPLE timer", put.code == HttpStatusCode.OK && get.json?["snapshot"]?["type"]?.GetValue<string>() == "SIMPLE"
            && get.json?["snapshot"]?["busy_bar_settings"]?["theme"]?.GetValue<string>() == "busy", get.text);
        var stale = await Send(http, HttpMethod.Put, "/api/busy/snapshot", Simple(60000, ts));
        var afterStale = await Get(http, "/api/busy/snapshot");
        Check("stale snapshot ignored with 200", stale.code == HttpStatusCode.OK && afterStale.json?["snapshot"]?["time_left_ms"]?.GetValue<long>() == 2500);
        var future = await Send(http, HttpMethod.Put, "/api/busy/snapshot", Simple(60000, Now(host) + 120_000));
        var badCard = await Send(http, HttpMethod.Put, "/api/busy/snapshot", new JsonObject { ["snapshot"] = new JsonObject { ["type"] = "SIMPLE", ["card_id"] = "x", ["is_paused"] = false, ["time_left_ms"] = 1 }, ["snapshot_timestamp_ms"] = Now(host) });
        Check("future and invalid snapshots rejected", future.code == HttpStatusCode.BadRequest && Err(future.json) == "Failed to parse snapshot" && badCard.code == HttpStatusCode.BadRequest);
        await Task.Delay(3000);
        var done = await Get(http, "/api/busy/snapshot");
        Check("SIMPLE timer finishes in real time", done.json?["snapshot"]?["type"]?.GetValue<string>() == "NOT_STARTED", done.text);

        long now = Now(host);
        var interval = new JsonObject
        {
            ["snapshot"] = new JsonObject
            {
                ["type"] = "INTERVAL",
                ["card_id"] = "11111111-2222-4333-8444-555555555555",
                ["is_paused"] = false,
                ["current_interval"] = 0,
                ["current_interval_time_total_ms"] = 300000,
                ["current_interval_time_left_ms"] = 800,
                ["interval_settings"] = new JsonObject { ["type"] = "INTERVAL", ["interval_work_ms"] = 300000, ["interval_rest_ms"] = 300000, ["interval_work_cycles_count"] = 2, ["is_autostart_enabled"] = true },
            },
            ["snapshot_timestamp_ms"] = now,
        };
        await Send(http, HttpMethod.Put, "/api/busy/snapshot", interval);
        await Task.Delay(1300);
        var rest = await Get(http, "/api/busy/snapshot");
        Check("INTERVAL advances work to rest with autostart", rest.json?["snapshot"]?["current_interval"]?.GetValue<int>() == 1
            && rest.json?["snapshot"]?["is_paused"]?.GetValue<bool>() == false, rest.text);
        await Send(http, HttpMethod.Put, "/api/busy/snapshot", new JsonObject { ["snapshot"] = new JsonObject { ["type"] = "NOT_STARTED" }, ["snapshot_timestamp_ms"] = Now(host) });

        var badSlot = await Get(http, "/api/busy/profiles/other");
        var prof = (await Get(http, "/api/busy/profiles/custom")).json!.AsObject();
        prof["title"] = "Deep work";
        prof["profile_timestamp_ms"] = Now(host);
        var putProf = await Send(http, HttpMethod.Put, "/api/busy/profiles/custom", prof);
        var readProf = await Get(http, "/api/busy/profiles/custom");
        Check("profiles slot validation and update", Err(badSlot.json) == "Invalid profile slot name" && putProf.code == HttpStatusCode.OK
            && readProf.json?["title"]?.GetValue<string>() == "Deep work", readProf.text);
    }

    static async Task StorageChecks(HttpClient http)
    {
        var w = await Send(http, HttpMethod.Post, "/api/storage/write?path=/ext/user_assets/test/hello.txt", Encoding.UTF8.GetBytes("hello"));
        var a = await Send(http, HttpMethod.Post, "/api/storage/write?path=/ext/user_assets/test/hello.txt&append=1", Encoding.UTF8.GetBytes(" world"));
        var r = await Get(http, "/api/storage/read?path=/ext/user_assets/test/hello.txt");
        var l = await Get(http, "/api/storage/list?path=/ext/user_assets/test");
        Check("storage write, append, read, list", w.code == HttpStatusCode.OK && a.code == HttpStatusCode.OK && r.text == "hello world"
            && l.json?["list"]?[0]?["size"]?.GetValue<long>() == 11, l.text);
        var chunked = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes("chunk")));
        var ch = await Send(http, HttpMethod.Post, "/api/storage/write?path=/ext/user_assets/test/c.txt", chunked, req => req.Headers.TransferEncodingChunked = true);
        Check("chunked upload rejected", ch.code == HttpStatusCode.BadRequest, ch.code.ToString());
        var rn = await Send(http, HttpMethod.Post, "/api/storage/rename?path=/ext/user_assets/test/hello.txt&new_path=/ext/user_assets/test/hi.txt");
        var rm = await Send(http, HttpMethod.Delete, "/api/storage/remove?path=/ext/user_assets/test");
        var gone = await Get(http, "/api/storage/list?path=/ext/user_assets/test");
        var badPath = await Get(http, "/api/storage/list?path=/etc");
        var status = await Get(http, "/api/storage/status");
        Check("storage rename, remove, status, path rules", rn.code == HttpStatusCode.OK && rm.code == HttpStatusCode.OK && gone.code == HttpStatusCode.BadRequest
            && badPath.code == HttpStatusCode.BadRequest && status.json?["total_bytes"]?.GetValue<long>() > 0);
    }

    static async Task DrawChecks(HttpClient http, SimulatorHost host)
    {
        var img = new RgbaImage(8, 8);
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) img.Set(x, y, 0, 255, 0, 255);
        var up = await Send(http, HttpMethod.Post, "/api/assets/upload?application_name=selftest&file=dot.png", Png.Encode(img));
        var draw = await Send(http, HttpMethod.Post, "/api/display/draw", new JsonObject
        {
            ["application_name"] = "selftest",
            ["elements"] = new JsonArray(
                new JsonObject { ["id"] = "img", ["type"] = "image", ["path"] = "dot.png", ["x"] = 0, ["y"] = 0, ["timeout"] = 0 },
                new JsonObject { ["id"] = "txt", ["type"] = "text", ["text"] = "HI", ["font"] = "normal", ["x"] = 20, ["y"] = 4, ["color"] = "#FF0000FF" }),
        });
        Check("asset upload and draw", up.code == HttpStatusCode.OK && draw.code == HttpStatusCode.OK, draw.text);
        var badFont = await Send(http, HttpMethod.Post, "/api/display/draw", new JsonObject
        {
            ["application_name"] = "selftest",
            ["elements"] = new JsonArray(new JsonObject { ["id"] = "t", ["type"] = "text", ["text"] = "x", ["font"] = "huge" }),
        });
        Check("draw field validation message", Err(badFont.json) == "elements[0].font value is invalid", badFont.text);
        var other = await Send(http, HttpMethod.Post, "/api/display/draw", new JsonObject
        {
            ["application_name"] = "other",
            ["priority"] = 50,
            ["elements"] = new JsonArray(new JsonObject { ["id"] = "t", ["type"] = "text", ["text"] = "x", ["font"] = "small" }),
        });
        Check("draw priority conflict 409", other.code == HttpStatusCode.Conflict && Err(other.json) == "Not drawn due to low priority");
        var scr = await Get(http, "/api/screen?display=0");
        var frame = Convert.FromBase64String(scr.text);
        bool green = frame[1] == 255 && frame[0] == 0 && frame[2] == 0;
        var back = Convert.FromBase64String((await Get(http, "/api/screen?display=1")).text);
        var badDisp = await Get(http, "/api/screen?display=2");
        Check("screen snapshot front BGR and back L4", frame.Length == 3456 && green && back.Length == 6400 && Err(badDisp.json) == "Wrong display");
        var del = await Send(http, HttpMethod.Delete, "/api/display/draw?application_name=selftest");
        var delAgain = await Send(http, HttpMethod.Delete, "/api/display/draw?application_name=selftest");
        Check("clear draw", del.code == HttpStatusCode.OK && delAgain.code == HttpStatusCode.BadRequest);
    }

    static async Task WifiChecks(HttpClient http)
    {
        var scanConnected = await Get(http, "/api/wifi/networks");
        var already = await Send(http, HttpMethod.Post, "/api/wifi/connect", new JsonObject { ["ssid"] = "SIM-Guest", ["password"] = "", ["security"] = "Open", ["ip_config"] = new JsonObject { ["ip_method"] = "dhcp" } });
        var missing = await Send(http, HttpMethod.Post, "/api/wifi/connect", new JsonObject { ["ssid"] = "x" });
        var disc = await Send(http, HttpMethod.Post, "/api/wifi/disconnect");
        var scan = await Get(http, "/api/wifi/networks");
        var wrongPw = await Send(http, HttpMethod.Post, "/api/wifi/connect", new JsonObject { ["ssid"] = "SIM-Network", ["password"] = "nope", ["security"] = "WPA2", ["ip_config"] = new JsonObject { ["ip_method"] = "dhcp" } });
        var ok = await Send(http, HttpMethod.Post, "/api/wifi/connect", new JsonObject { ["ssid"] = "SIM-Network", ["password"] = "simulator", ["security"] = "WPA2", ["ip_config"] = new JsonObject { ["ip_method"] = "dhcp" } });
        var st = await Get(http, "/api/wifi/status");
        Check("wifi scan, connect, disconnect rules", Err(scanConnected.json) == "Scan not possible when connected" && Err(already.json) == "Already connected"
            && Err(missing.json) == "Key password is missing" && disc.code == HttpStatusCode.OK && scan.json?["count"]?.GetValue<int>() > 0
            && Err(wrongPw.json) == "Authentication failed" && ok.code == HttpStatusCode.OK && st.json?["ssid"]?.GetValue<string>() == "SIM-Network", st.text);
    }

    static byte[] TarGz(Dictionary<string, string> files)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true))
        using (var tar = new TarWriter(gz, TarEntryFormat.Ustar, false))
        {
            foreach (var (name, content) in files)
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) });
        }
        return ms.ToArray();
    }

    static async Task AppsChecks(HttpClient http)
    {
        var list = await Get(http, "/api/apps/list");
        var settings = await Get(http, "/api/apps/settings?app_id=sim.example.clock");
        var noSchema = await Get(http, "/api/apps/settings?app_id=sim.example.counter");
        Check("apps list and settings", list.json?["apps"]?.AsArray().Count == 2 && settings.json?["values"]?["show_seconds"]?.GetValue<bool>() == true
            && Err(noSchema.json) == "Application has no settings schema");
        var pkg = TarGz(new()
        {
            ["selftest.app.demo/appmeta/manifest.json"] = """{"format_version":1,"id":"selftest.app.demo","name":"Demo","version":"1.0.0","api_version":"29.0.0"}""",
            ["selftest.app.demo/scripts/main.js"] = "// demo",
        });
        var stage = await Send(http, HttpMethod.Post, "/api/apps/stage", pkg);
        long key = stage.json?["install_key"]?.GetValue<long>() ?? 0;
        var install = await Send(http, HttpMethod.Post, $"/api/apps/install?install_key={key}");
        var list2 = await Get(http, "/api/apps/list");
        var launch = await Send(http, HttpMethod.Post, "/api/apps/launch?app_id=selftest.app.demo");
        var running = await Get(http, "/api/apps/running");
        var quit = await Send(http, HttpMethod.Post, "/api/apps/quit");
        var quit2 = await Send(http, HttpMethod.Post, "/api/apps/quit");
        Check("app stage, install, launch, quit", stage.code == HttpStatusCode.OK && install.code == HttpStatusCode.OK && list2.json?["apps"]?.AsArray().Count == 3
            && launch.code == HttpStatusCode.OK && running.json?["app_id"]?.GetValue<string>() == "selftest.app.demo" && quit.code == HttpStatusCode.OK
            && quit2.code == HttpStatusCode.Conflict, stage.text);
        var badPkg = await Send(http, HttpMethod.Post, "/api/apps/stage", Encoding.UTF8.GetBytes("not a tar file at all, definitely not"));
        Check("bad package error_code", badPkg.code == HttpStatusCode.BadRequest && badPkg.json?["error_code"] != null, badPkg.text);
    }

    static async Task<BSBState.State?> ReceiveState(ClientWebSocket ws, int timeoutMs = 3000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var buf = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (r.EndOfMessage) return BSBState.State.Parser.ParseFrom(ms.ToArray());
        }
    }

    static Task SendText(ClientWebSocket ws, string text) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    static async Task WebSocketChecks(SimulatorHost host)
    {
        var wsUri = new Uri(host.Url.Replace("http://", "ws://") + "/api/status/ws");
        var clients = new List<ClientWebSocket>();
        try
        {
            var ws = new ClientWebSocket();
            clients.Add(ws);
            await ws.ConnectAsync(wsUri, CancellationToken.None);
            await SendText(ws, """{"enable":true,"send":"all"}""");
            var seen = new HashSet<BSBState.StateUpdate.StateOneofCase>();
            BSBFrame.Frame? frame = null;
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && !(seen.Contains(BSBState.StateUpdate.StateOneofCase.Timer) && frame != null))
            {
                var msg = await ReceiveState(ws);
                if (msg == null) break;
                foreach (var u in msg.Updates)
                {
                    seen.Add(u.StateCase);
                    if (u.StateCase == BSBState.StateUpdate.StateOneofCase.Frame) frame = u.Frame;
                }
            }
            Check("ws send all includes timer, power, profiles", seen.Contains(BSBState.StateUpdate.StateOneofCase.Timer)
                && seen.Contains(BSBState.StateUpdate.StateOneofCase.Power) && seen.Contains(BSBState.StateUpdate.StateOneofCase.TimerProfiles));
            byte[] pixels = frame == null ? [] : frame.Encoding == BSBFrame.Encoding.RunLength ? Rle.Decode(frame.Data.Span, 3) : frame.Data.ToByteArray();
            Check("ws front frame decodes to 3456 bytes", frame != null && frame.Width == 72 && frame.Height == 16 && pixels.Length == 3456,
                frame == null ? "no frame" : $"{frame.Encoding} {pixels.Length}");

            using (var http = new HttpClient { BaseAddress = new Uri(host.Url) })
                await http.PostAsync("/api/input?key=up", null);
            bool gotInput = false;
            deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && !gotInput)
            {
                var msg = await ReceiveState(ws);
                if (msg == null) break;
                gotInput = msg.Updates.Any(u => u.StateCase == BSBState.StateUpdate.StateOneofCase.Input && u.Input.EncoderEvent?.Delta == 1);
            }
            Check("ws input event from POST /api/input", gotInput);

            var hb = await ReceiveState(ws, 2500);
            Check("ws heartbeat within 2 s", hb != null && hb.Timestamp > 0);

            for (int i = 0; i < 3; i++)
            {
                var c = new ClientWebSocket();
                clients.Add(c);
                await c.ConnectAsync(wsUri, CancellationToken.None);
            }
            var fifth = new ClientWebSocket();
            clients.Add(fifth);
            await fifth.ConnectAsync(wsUri, CancellationToken.None);
            var err = await ReceiveState(fifth);
            Check("ws fifth client gets RESOURCE_LIMIT", err?.Error != null && err.Error.Cause == BSBError.Cause.ResourceLimit && err.Error.Severity == BSBError.Severity.Fatal);
        }
        finally
        {
            foreach (var c in clients)
            {
                try
                {
                    if (c.State == WebSocketState.Open)
                        await c.CloseAsync(WebSocketCloseStatus.NormalClosure, null, new CancellationTokenSource(1000).Token);
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
                c.Dispose();
            }
        }
    }

    static async Task UpdateChecks(HttpClient http, SimulatorHost host)
    {
        var before = (await Get(http, "/api/status/system")).json?["boot_time"]?.GetValue<long>() ?? 0;
        await Task.Delay(1100);
        var bundle = TarGz(new() { ["update.json"] = """{"version":"9.9.9","target":22}""", ["firmware.bin"] = new string('x', 2048) });
        var noLen = await Send(http, HttpMethod.Post, "/api/update", new StreamContent(new MemoryStream(bundle)), r => r.Headers.TransferEncodingChunked = true);
        Check("firmware upload without Content-Length rejected", noLen.code == HttpStatusCode.BadRequest);
        var up = await Send(http, HttpMethod.Post, "/api/update", bundle);
        Check("firmware upload accepted", up.code == HttpStatusCode.OK && up.json?["message"]?.GetValue<string>() == "Update accepted. System will reboot.", up.text);
        long after = before;
        string? version = null;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(300);
            try
            {
                var sys = await Get(http, "/api/status/system");
                after = sys.json?["boot_time"]?.GetValue<long>() ?? before;
                if (after != before)
                {
                    version = (await Get(http, "/api/status/firmware")).json?["version"]?.GetValue<string>();
                    break;
                }
            }
            catch (HttpRequestException) { }
        }
        Check("simulated reboot changes boot_time and version", after > before && version == "9.9.9", $"boot {before} -> {after}, version {version}");
    }

    static async Task OldApiChecks()
    {
        await using var host = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0", Scenario = "old-api" });
        using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
        var v = await Get(http, "/api/version");
        var tokens = await Get(http, "/api/access/tokens");
        var transport = await Get(http, "/api/transport");
        Check("old-api reports 18.3.0 and gates newer endpoints", v.json?["api_semver"]?.GetValue<string>() == "18.3.0"
            && tokens.code == HttpStatusCode.BadRequest && Err(tokens.json) == "Bad Request" && transport.code == HttpStatusCode.OK);
    }

    static async Task LockedWifiChecks()
    {
        await using var host = await SimulatorHost.StartAsync(new SimulatorOptions { Urls = "http://127.0.0.1:0", Scenario = "locked-wifi" });
        using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
        var t = await Get(http, "/api/transport");
        var a = await Get(http, "/api/access");
        var n = await Get(http, "/api/name");
        Check("locked-wifi scenario", t.json?["type"]?.GetValue<string>() == "wifi" && a.json?["mode"]?.GetValue<string>() == "disabled" && n.code == HttpStatusCode.Forbidden);
    }
}
