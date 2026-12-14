// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Capabilities;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Tests;

public sealed record EndpointCase(string Name, Func<IBusyBarClient, Task> Call, string Method, string PathAndQuery, string? Body = null, string? Response = null)
{
    public override string ToString() => Name;
}

/// <summary>One request per endpoint: request line, query and JSON body.</summary>
public class EndpointCoverageTests
{
    private static MemoryStream Bytes(int n) => new(Enumerable.Range(0, n).Select(i => (byte)i).ToArray());

    public static IEnumerable<EndpointCase> Cases()
    {
        yield return new("version", c => c.System.GetVersionAsync(), "GET", "/api/version", Response: "{\"api_semver\":\"29.1.0\"}");
        yield return new("transport", c => c.System.GetTransportAsync(), "GET", "/api/transport", Response: "{\"type\":\"usb\"}");
        yield return new("access get", c => c.Access.GetAsync(), "GET", "/api/access");
        yield return new("access set key", c => c.Access.SetAsync(AccessMode.Key, "12345678"), "POST", "/api/access?mode=key&key=12345678");
        yield return new("access set enabled", c => c.Access.SetAsync(AccessMode.Enabled), "POST", "/api/access?mode=enabled");
        yield return new("tokens list", c => c.Access.ListTokensAsync(), "GET", "/api/access/tokens");
        yield return new("tokens create", c => c.Access.CreateTokenAsync("my-pc"), "POST", "/api/access/tokens", "{\"name\":\"my-pc\"}");
        yield return new("tokens revoke all", c => c.Access.RevokeAllTokensAsync(), "DELETE", "/api/access/tokens");
        yield return new("tokens revoke one", c => c.Access.RevokeTokenAsync("AbCd1234"), "DELETE", "/api/access/tokens/AbCd1234");
        yield return new("name get", c => c.Name.GetAsync(), "GET", "/api/name");
        yield return new("name set", c => c.Name.SetAsync("Desk"), "POST", "/api/name", "{\"name\":\"Desk\"}");
        yield return new("status", c => c.System.GetStatusAsync(), "GET", "/api/status");
        yield return new("status device", c => c.System.GetDeviceAsync(), "GET", "/api/status/device");
        yield return new("status firmware", c => c.System.GetFirmwareAsync(), "GET", "/api/status/firmware");
        yield return new("status system", c => c.System.GetSystemAsync(), "GET", "/api/status/system");
        yield return new("status power", c => c.System.GetPowerAsync(), "GET", "/api/status/power");
        yield return new("log dump", c => c.System.DumpLogAsync("dump_1"), "POST", "/api/log_dump?filename=dump_1");
        yield return new("log dump default", c => c.System.DumpLogAsync(), "POST", "/api/log_dump");
        yield return new("time get", c => c.Time.GetAsync(), "GET", "/api/time");
        yield return new("time set", c => c.Time.SetAsync(new DateTimeOffset(2025, 10, 2, 14, 30, 45, TimeSpan.FromHours(4))),
            "POST", "/api/time/timestamp?timestamp=2025-10-02T10%3A30%3A45Z");
        yield return new("timezone get", c => c.Time.GetTimezoneAsync(), "GET", "/api/time/timezone");
        yield return new("timezone set", c => c.Time.SetTimezoneAsync("Europe/Berlin"), "POST", "/api/time/timezone?timezone=Europe%2FBerlin");
        yield return new("tzlist", c => c.Time.GetTimezoneListAsync(), "GET", "/api/time/tzlist");
        yield return new("brightness get", c => c.Display.GetBrightnessAsync(), "GET", "/api/display/brightness");
        yield return new("brightness set level", c => c.Display.SetBrightnessAsync(Brightness.Fixed(57)), "POST", "/api/display/brightness?value=57");
        yield return new("brightness set auto", c => c.Display.SetBrightnessAsync(Brightness.Auto), "POST", "/api/display/brightness?value=auto");
        yield return new("volume get", c => c.Audio.GetVolumeAsync(), "GET", "/api/audio/volume");
        yield return new("volume set", c => c.Audio.SetVolumeAsync(40), "POST", "/api/audio/volume?volume=40");
        yield return new("volume set silent", c => c.Audio.SetVolumeAsync(40, silent: true), "POST", "/api/audio/volume?volume=40&silent=1");
        yield return new("audio play", c => c.Audio.PlayAsync(new PlayAudioRequest { ApplicationName = "app", StockPath = "shared/volume_change.snd" }),
            "POST", "/api/audio/play", "{\"application_name\":\"app\",\"stock_path\":\"shared/volume_change.snd\"}");
        yield return new("audio stop", c => c.Audio.StopAsync(), "DELETE", "/api/audio/play");
        yield return new("assets upload", c => c.Assets.UploadAsync("my_app", "img/a.png", Bytes(10), 10), "POST", "/api/assets/upload?application_name=my_app&file=img%2Fa.png");
        yield return new("assets delete", c => c.Assets.DeleteAllAsync("my_app"), "DELETE", "/api/assets/upload?application_name=my_app");
        yield return new("draw", c => c.Assets.DrawAsync(new DrawRequest
        {
            ApplicationName = "my_app",
            Elements = [new TextElement { Id = "0", Text = "Hi", Font = DrawFont.Small }],
        }), "POST", "/api/display/draw", "{\"application_name\":\"my_app\",\"elements\":[{\"type\":\"text\",\"text\":\"Hi\",\"font\":\"small\",\"id\":\"0\"}]}");
        yield return new("draw clear by query", c => c.Assets.ClearDrawAsync("my_app"), "DELETE", "/api/display/draw?application_name=my_app");
        yield return new("draw clear by body", c => c.Assets.ClearDrawAsync("my_app", ["a", "b"]), "DELETE", "/api/display/draw",
            "{\"application_name\":\"my_app\",\"element_ids\":[\"a\",\"b\"]}");
        yield return new("screen front", c => c.Screen.GetFrameAsync(DisplayId.Front), "GET", "/api/screen?display=0", Response: "AAAA");
        yield return new("screen back", c => c.Screen.GetFrameAsync(DisplayId.Back), "GET", "/api/screen?display=1", Response: "AAAA");
        yield return new("input", c => c.Input.SendKeyAsync(InputKey.Start), "POST", "/api/input?key=start");
        yield return new("input switch", c => c.Input.SendKeyAsync(InputKey.Settings), "POST", "/api/input?key=settings");
        yield return new("snapshot get", c => c.Timer.GetSnapshotAsync(), "GET", "/api/busy/snapshot");
        yield return new("snapshot put stop", c => c.Timer.SetSnapshotAsync(new BusySnapshotDocument { Snapshot = TimerSnapshot.NotStarted, SnapshotTimestampMs = 1700000000000 }),
            "PUT", "/api/busy/snapshot", "{\"snapshot\":{\"type\":\"NOT_STARTED\"},\"snapshot_timestamp_ms\":1700000000000}");
        yield return new("profile get busy", c => c.Timer.GetProfileAsync(ProfileSlot.Busy), "GET", "/api/busy/profiles/busy");
        yield return new("profile put custom", c => c.Timer.SetProfileAsync(ProfileSlot.Custom, new BusyProfile
        {
            Id = "00000000-0000-4000-8000-000000000001",
            Title = "T",
            TimerSettings = TimerSettings.Infinite(),
            ProfileTimestampMs = 5,
        }), "PUT", "/api/busy/profiles/custom",
            "{\"sort_order\":0,\"title\":\"T\",\"id\":\"00000000-0000-4000-8000-000000000001\",\"timer_settings\":{\"type\":\"INFINITE\"},\"busy_bar_settings\":{\"theme\":\"busy\",\"show_work_phase_only\":false,\"trigger_smart_home\":true},\"profile_timestamp_ms\":5}");
        yield return new("wifi status", c => c.Wifi.GetStatusAsync(), "GET", "/api/wifi/status");
        yield return new("wifi scan", c => c.Wifi.ScanAsync(), "GET", "/api/wifi/networks");
        yield return new("wifi connect", c => c.Wifi.ConnectAsync(new WifiConnectRequest { Ssid = "Lab", Security = WifiSecurity.Open }),
            "POST", "/api/wifi/connect", "{\"ssid\":\"Lab\",\"password\":\"\",\"security\":\"Open\",\"ip_config\":{\"ip_method\":\"dhcp\"}}");
        yield return new("wifi disconnect", c => c.Wifi.DisconnectAsync(), "POST", "/api/wifi/disconnect");
        yield return new("ble status", c => c.Ble.GetStatusAsync(), "GET", "/api/ble/status");
        yield return new("ble enable", c => c.Ble.EnableAsync(), "POST", "/api/ble/enable");
        yield return new("ble disable", c => c.Ble.DisableAsync(), "POST", "/api/ble/disable");
        yield return new("ble forget", c => c.Ble.ForgetPairingAsync(), "DELETE", "/api/ble/pairing");
        yield return new("matter status", c => c.SmartHome.GetPairingAsync(), "GET", "/api/smart_home/pairing");
        yield return new("matter start", c => c.SmartHome.StartPairingAsync(), "POST", "/api/smart_home/pairing");
        yield return new("matter erase", c => c.SmartHome.EraseAllPairingsAsync(), "DELETE", "/api/smart_home/pairing");
        yield return new("switch get", c => c.SmartHome.GetSwitchAsync(), "GET", "/api/smart_home/switch");
        yield return new("switch set", c => c.SmartHome.SetSwitchAsync(new SmartHomeSwitchState { State = true, Startup = SwitchStartup.Last }),
            "POST", "/api/smart_home/switch", "{\"state\":true,\"startup\":\"last\"}");
        yield return new("storage list", c => c.Storage.ListAsync("/ext"), "GET", "/api/storage/list?path=%2Fext");
        yield return new("storage read", c => c.Storage.ReadAsync("/ext/log.txt"), "GET", "/api/storage/read?path=%2Fext%2Flog.txt");
        yield return new("storage write", c => c.Storage.WriteAsync("/ext/user_assets/a.bin", Bytes(3), 3), "POST", "/api/storage/write?path=%2Fext%2Fuser_assets%2Fa.bin");
        yield return new("storage append", c => c.Storage.WriteAsync("/ext/user_assets/a.bin", Bytes(3), 3, append: true), "POST", "/api/storage/write?path=%2Fext%2Fuser_assets%2Fa.bin&append=1");
        yield return new("storage remove", c => c.Storage.RemoveAsync("/ext/user_assets/x"), "DELETE", "/api/storage/remove?path=%2Fext%2Fuser_assets%2Fx");
        yield return new("storage mkdir", c => c.Storage.MakeDirectoryAsync("/ext/user_assets/d"), "POST", "/api/storage/mkdir?path=%2Fext%2Fuser_assets%2Fd");
        yield return new("storage rename", c => c.Storage.RenameAsync("/ext/a", "/ext/b"), "POST", "/api/storage/rename?path=%2Fext%2Fa&new_path=%2Fext%2Fb");
        yield return new("storage status", c => c.Storage.GetStatusAsync(), "GET", "/api/storage/status");
        yield return new("update upload", c => c.Update.UploadAsync(Bytes(8), 8), "POST", "/api/update");
        yield return new("update check", c => c.Update.CheckAsync(), "POST", "/api/update/check");
        yield return new("update status", c => c.Update.GetStatusAsync(), "GET", "/api/update/status");
        yield return new("update changelog", c => c.Update.GetChangelogAsync("1.2.3"), "GET", "/api/update/changelog?version=1.2.3");
        yield return new("update install", c => c.Update.InstallAsync("1.2.3"), "POST", "/api/update/install?version=1.2.3");
        yield return new("update abort", c => c.Update.AbortDownloadAsync(), "POST", "/api/update/abort_download");
        yield return new("autoupdate get", c => c.Update.GetAutoUpdateAsync(), "GET", "/api/update/autoupdate");
        yield return new("autoupdate set", c => c.Update.SetAutoUpdateAsync(new AutoUpdateSettings { IsEnabled = true, IntervalStart = "01:00" }),
            "POST", "/api/update/autoupdate", "{\"is_enabled\":true,\"interval_start\":\"01:00\"}");
        yield return new("account info", c => c.Account.GetInfoAsync(), "GET", "/api/account/info");
        yield return new("account status", c => c.Account.GetStatusAsync(), "GET", "/api/account/status");
        yield return new("account link", c => c.Account.LinkAsync(), "POST", "/api/account/link");
        yield return new("account unlink", c => c.Account.UnlinkAsync(), "DELETE", "/api/account");
        yield return new("account backend get", c => c.Account.GetBackendAsync(), "GET", "/api/account/backend");
        yield return new("account backend set", c => c.Account.SetBackendAsync(new AccountBackend { ServerUrl = "mqtts://broker.example:8883", ClientCertType = ClientCertType.None }),
            "PUT", "/api/account/backend", "{\"server_url\":\"mqtts://broker.example:8883\",\"client_cert_type\":\"none\",\"ignore_server_cert\":false}");
        yield return new("apps list", c => c.Apps.ListAsync(), "GET", "/api/apps/list");
        yield return new("apps stage", c => c.Apps.StageAsync(Bytes(5), 5), "POST", "/api/apps/stage");
        yield return new("apps install", c => c.Apps.InstallAsync(123456789), "POST", "/api/apps/install?install_key=123456789");
        yield return new("apps launch", c => c.Apps.LaunchAsync("com.example.app"), "POST", "/api/apps/launch?app_id=com.example.app");
        yield return new("apps quit", c => c.Apps.QuitAsync(), "POST", "/api/apps/quit");
        yield return new("apps delete", c => c.Apps.DeleteAsync("com.example.app"), "DELETE", "/api/apps?app_id=com.example.app");
        yield return new("apps settings get", c => c.Apps.GetSettingsAsync("com.example.app"), "GET", "/api/apps/settings?app_id=com.example.app");
        yield return new("apps settings put", c => c.Apps.SetSettingsAsync("com.example.app", new AppSettingsDocument { Version = 1, Values = new JsonObject { ["volume"] = 5 } }),
            "PUT", "/api/apps/settings?app_id=com.example.app", "{\"version\":1,\"values\":{\"volume\":5}}");
        yield return new("apps settings reset", c => c.Apps.ResetSettingsAsync("com.example.app"), "DELETE", "/api/apps/settings?app_id=com.example.app");
        yield return new("apps running", c => c.Apps.GetRunningAsync(), "GET", "/api/apps/running");
        yield return new("apps queue get", c => c.Apps.GetQueueAsync(), "GET", "/api/apps/queue", Response: "{\"result\":[]}");
        yield return new("apps queue add", c => c.Apps.EnqueueAsync(new AppQueueAddRequest
        {
            Operations = [new AppQueueRequestEntry { AppId = "com.example.app", Operation = AppQueueOperation.InstallFrom("http://apps.example/a.tgz") }],
        }), "POST", "/api/apps/queue", "{\"operations\":[{\"app_id\":\"com.example.app\",\"operation\":{\"type\":\"install\",\"url\":\"http://apps.example/a.tgz\"}}]}", "{\"result\":[]}");
        yield return new("apps queue cancel one", c => c.Apps.CancelQueueItemAsync(7), "POST", "/api/apps/queue/cancel", "{\"item_id\":7}");
        yield return new("apps queue cancel all", c => c.Apps.CancelAllQueuedAsync(), "POST", "/api/apps/queue/cancel", "{\"all\":true}");
    }

    public static TheoryData<EndpointCase> Data()
    {
        var d = new TheoryData<EndpointCase>();
        foreach (var c in Cases()) d.Add(c);
        return d;
    }

    [Theory]
    [MemberData(nameof(Data))]
    public async Task Request_line_query_and_body_match(EndpointCase c)
    {
        var (client, handler) = TestClient.Create();
        if (c.Response is not null)
            handler.On(r => true, () => FakeHandler.Response(200, c.Response, c.Response.StartsWith('{') ? "application/json" : "image/bmp"));
        await c.Call(client);
        var r = Assert.Single(handler.Requests);
        Assert.Equal(c.Method, r.Method.Method);
        Assert.Equal(c.PathAndQuery, r.PathAndQuery);
        if (c.Body is not null)
        {
            Assert.Equal(c.Body, r.BodyText);
            Assert.Equal("application/json", r.ContentType);
        }
        Assert.False(r.HasHeader("X-API-Token"));
        Assert.False(r.HasHeader("X-API-Sem-Ver"));
    }

    [Fact]
    public void Every_documented_endpoint_except_websocket_has_a_client_case()
    {
        var covered = Cases().Select(c => (c.Method, Template(c.PathAndQuery))).ToHashSet();
        var missing = ApiEndpoints.All.Where(e => !e.IsWebSocket && !covered.Contains((e.Method, e.Path))).Select(e => $"{e.Method} {e.Path}").ToList();
        Assert.Empty(missing);
        Assert.Equal(85, ApiEndpoints.All.Count);
    }

    private static string Template(string pathAndQuery)
    {
        var p = pathAndQuery.Split('?')[0];
        if (p.StartsWith("/api/busy/profiles/")) return "/api/busy/profiles/{slot}";
        if (p.StartsWith("/api/access/tokens/")) return "/api/access/tokens/{short_id}";
        return p;
    }
}
