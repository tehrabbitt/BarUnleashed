// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Json;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Tests;

public class JsonModelTests
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    [Fact]
    public async Task Status_parses_with_unknown_fields_and_optional_fields_missing()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/status", """
            {"device":{"serial_number":"0011AABB","usb_mac":"02:00:00:00:00:01","otp_valid":true,"firmware_security":"secure","future_field":{"a":1}},
             "firmware":{"version":"1.1.1","target":21,"branch":"release","build_date":"2025-01-01","commit_hash":"abc","intercom_version":"3","matter_version":"1"},
             "system":{"api_semver":"29.1.0","uptime":"01d 30h 02m 03s","boot_time":1700000000,"auto_update_enabled":false},
             "power":{"state":"charging","battery_charge":"85","battery_voltage":4100,"battery_current":-120,"usb_voltage":5000},
             "extra":[1,2,3]}
            """);
        var s = await client.System.GetStatusAsync();
        Assert.Equal("0011AABB", s.Device!.SerialNumber);
        Assert.Null(s.Device.WifiMac);
        Assert.Equal(FirmwareSecurity.Secure, s.Device.FirmwareSecurity);
        Assert.Equal("f21", s.Firmware!.TargetName);
        Assert.Null(s.Firmware.NwpVersion);
        Assert.Equal(1700000000, s.System!.BootTime);
        Assert.Equal(PowerState.Charging, s.Power!.State);
        Assert.Equal(85, s.Power.BatteryCharge);
        Assert.Equal(-120, s.Power.BatteryCurrent);
    }

    [Fact]
    public void Unknown_enum_values_become_unknown()
    {
        var p = JsonSerializer.Deserialize("""{"state":"plasma","battery_charge":5}""", J.StatusPower)!;
        Assert.Equal(PowerState.Unknown, p.State);
        var w = JsonSerializer.Deserialize("""{"state":"teleporting","security":"WPA4"}""", J.WifiStatus)!;
        Assert.Equal(WifiState.Unknown, w.State);
        Assert.Equal(WifiSecurity.Unknown, w.Security);
    }

    [Fact]
    public void Enum_wire_names_with_symbols_parse()
    {
        var n = JsonSerializer.Deserialize("""{"count":2,"networks":[{"ssid":"a","security":"WPA/WPA2","rssi":-50},{"ssid":"b","security":"WPA2/WPA3","rssi":"-70"}]}""", J.WifiNetworkList)!;
        Assert.Equal(WifiSecurity.WpaWpa2, n.Networks[0].Security);
        Assert.Equal(WifiSecurity.Wpa2Wpa3, n.Networks[1].Security);
        Assert.Equal(-70, n.Networks[1].Rssi);
        var b = JsonSerializer.Deserialize("""{"status":"internal error"}""", J.BleStatus)!;
        Assert.Equal(BleState.Error, b.Status);
    }

    [Fact]
    public void Token_timestamps_accept_decimal_strings()
    {
        var t = JsonSerializer.Deserialize("""{"tokens":[{"short_id":"AbCdEfGh","display_id":"AbCdEfGh…xyz123","name":"pc","created_at":"1761060863000","last_used_at":"0"}]}""", J.AccessTokenList)!;
        Assert.Equal(1761060863000, t.Tokens[0].CreatedAt);
        Assert.Equal(0, t.Tokens[0].LastUsedAt);
        Assert.Null(t.Tokens[0].Token);
    }

    [Fact]
    public void Strings_accept_numbers()
    {
        var d = JsonSerializer.Deserialize("""{"serial_number":12345,"otp_timestamp":1700000000,"firmware_security":"unknown"}""", J.StatusDevice)!;
        Assert.Equal("12345", d.SerialNumber);
        Assert.Equal("1700000000", d.OtpTimestamp);
    }

    [Fact]
    public void Smart_home_payload_available_until_string()
    {
        var p = JsonSerializer.Deserialize("""{"available_until":"1761060863000","qr_code":"MT:FAKE","manual_code":"00000000000"}""", J.SmartHomePairingPayload)!;
        Assert.Equal(1761060863000, p.AvailableUntil);
        Assert.Equal("MT:FAKE", p.QrCode);
    }

    [Fact]
    public void Update_status_parses_all_parts()
    {
        var u = JsonSerializer.Deserialize("""
            {"install":{"is_allowed":true,"event":"action_progress","action":"sha_verification","status":"ok","detail":"",
              "download":{"speed_bytes_per_sec":1000,"received_bytes":500,"total_bytes":1000}},
             "check":{"available_version":"1.2.3","event":"stop","status":"available"}}
            """, J.UpdateStatus)!;
        Assert.Equal(UpdateAction.ShaVerification, u.Install!.Action);
        Assert.Equal(UpdateEvent.ActionProgress, u.Install.Event);
        Assert.Equal(500, u.Install.Download!.ReceivedBytes);
        Assert.Equal(UpdateCheckStatus.Available, u.Check!.Status);
    }

    [Fact]
    public void Interval_snapshot_round_trips_with_snake_case()
    {
        const string json = """{"snapshot":{"type":"INTERVAL","card_id":"00000000-0000-4000-8000-000000000001","is_paused":false,"current_interval":1,"current_interval_time_total_ms":300000,"current_interval_time_left_ms":120000,"interval_settings":{"type":"INTERVAL","interval_work_ms":1500000,"interval_rest_ms":300000,"interval_work_cycles_count":4,"is_autostart_enabled":true},"busy_bar_settings":{"theme":"coding","show_work_phase_only":true,"trigger_smart_home":false}},"snapshot_timestamp_ms":1700000000123}""";
        var doc = JsonSerializer.Deserialize(json, J.BusySnapshotDocument)!;
        Assert.Equal(TimerType.Interval, doc.Snapshot.Type);
        Assert.Equal(1, doc.Snapshot.CurrentInterval);
        Assert.Equal(4, doc.Snapshot.IntervalSettings!.IntervalWorkCyclesCount);
        Assert.Equal("coding", doc.Snapshot.BusyBarSettings!.Theme);
        Assert.Equal(json, JsonSerializer.Serialize(doc, J.BusySnapshotDocument));
    }

    [Fact]
    public void Snapshot_without_bar_settings_gets_device_defaults()
    {
        var doc = JsonSerializer.Deserialize("""{"snapshot":{"type":"SIMPLE","card_id":"x","is_paused":true,"time_left_ms":1000,"busy_bar_settings":{}},"snapshot_timestamp_ms":1}""", J.BusySnapshotDocument)!;
        Assert.Equal("busy", doc.Snapshot.BusyBarSettings!.Theme);
        Assert.True(doc.Snapshot.BusyBarSettings.TriggerSmartHome);
    }

    [Fact]
    public void Profile_with_simple_settings_parses()
    {
        var p = JsonSerializer.Deserialize("""{"sort_order":1,"title":"Focus","id":"00000000-0000-4000-8000-000000000002","timer_settings":{"type":"SIMPLE","total_time_ms":1500000},"busy_bar_settings":{"theme":"busy","show_work_phase_only":false,"trigger_smart_home":true},"profile_timestamp_ms":42}""", J.BusyProfile)!;
        Assert.Equal(TimerType.Simple, p.TimerSettings.Type);
        Assert.Equal(1500000, p.TimerSettings.TotalTimeMs);
        Assert.Equal(42, p.ProfileTimestampMs);
    }

    [Fact]
    public void Draw_request_serializes_all_element_types()
    {
        var req = new DrawRequest
        {
            ApplicationName = "my_app",
            Priority = 60,
            LedNotificationColor = "#FF0000FF",
            Elements =
            [
                new TextElement { Id = "t", Text = "Hello", Font = DrawFont.ExtraLarge, Align = DrawAlign.Center, X = 36, Y = 8, Display = DisplayTarget.Front, Timeout = 10 },
                new ImageElement { Id = "i", Path = "status.png" },
                new AnimationElement { Id = "a", StockPath = "shared/on_air_72x16.anim", Loop = true, Section = "default" },
                new CountdownElement { Id = "c", Timestamp = "1700000000", Direction = CountdownDirection.TimeLeft, ShowHours = ShowHours.WhenNonZero },
                new RectangleElement { Id = "r", Width = 10, Height = 4, Fill = RectangleFill.GradientHorizontal, FillColors = ["#FFFFFFFF", "#00000000"] },
                new XpmBitmapElement { Id = "x", Data = "! XPM2\n1 1 1 1\na c #FFFFFF\na", Display = DisplayTarget.Back },
            ],
        };
        Assert.Empty(req.Validate());
        var node = JsonDocument.Parse(JsonSerializer.Serialize(req, J.DrawRequest)).RootElement;
        Assert.Equal(60, node.GetProperty("priority").GetInt32());
        var els = node.GetProperty("elements");
        Assert.Equal("text", els[0].GetProperty("type").GetString());
        Assert.Equal("extra_large", els[0].GetProperty("font").GetString());
        Assert.Equal("center", els[0].GetProperty("align").GetString());
        Assert.Equal("image", els[1].GetProperty("type").GetString());
        Assert.False(els[1].TryGetProperty("stock_path", out _));
        Assert.Equal("animation", els[2].GetProperty("type").GetString());
        Assert.Equal("time_left", els[3].GetProperty("direction").GetString());
        Assert.Equal("when_non_zero", els[3].GetProperty("show_hours").GetString());
        Assert.Equal("gradient_h", els[4].GetProperty("fill").GetString());
        Assert.Equal("xpmbitmap", els[5].GetProperty("type").GetString());
        Assert.Equal("back", els[5].GetProperty("display").GetString());
    }

    [Fact]
    public void Wifi_connect_static_ip_serializes()
    {
        var r = new WifiConnectRequest { Ssid = "Lab", Password = "not-a-real-pass", Security = WifiSecurity.Wpa2, IpConfig = WifiIpConfig.Static("192.0.2.10", "255.255.255.0", "192.0.2.1") };
        Assert.Equal("""{"ssid":"Lab","password":"not-a-real-pass","security":"WPA2","ip_config":{"ip_method":"static","address":"192.0.2.10","mask":"255.255.255.0","gateway":"192.0.2.1"}}""",
            JsonSerializer.Serialize(r, J.WifiConnectRequest));
    }

    [Fact]
    public void Brightness_parses_string_values()
    {
        Assert.True(Brightness.Parse("auto").IsAuto);
        Assert.Equal(57, Brightness.Parse("57").Level);
        Assert.False(Brightness.Parse("57").IsAuto);
        Assert.Equal(100, Brightness.Parse("150").Level);
        Assert.Throws<ArgumentOutOfRangeException>(() => Brightness.Fixed(101));
    }

    [Fact]
    public void Apps_stage_result_parses_installed_copy()
    {
        var r = JsonSerializer.Deserialize("""{"result":"OK","install_key":123456789,"staged":{"id":"com.example.app","name":"A","version":"1.1.0","api_version":"1.0.0","author":"x","description":"d","icon_path":"/p","is_debug":false},"installed":{"id":"com.example.app","version":"1.0.0"}}""", J.AppStageResult)!;
        Assert.Equal(123456789, r.InstallKey);
        Assert.Equal("1.1.0", r.Staged!.Version);
        Assert.Equal("1.0.0", r.Installed!.Version);
    }

    [Fact]
    public void App_queue_items_parse_with_unknown_error_codes()
    {
        var q = JsonSerializer.Deserialize("""{"result":[{"item_id":1,"app_id":"a.b.c","operation":{"type":"install","url":"http://x"},"status":"in_progress","detail":{"step":"download","progress":0.5}}]}""", J.AppQueueList)!;
        Assert.Equal(AppQueueStatus.InProgress, q.Result[0].Status);
        Assert.Equal(0.5, q.Result[0].Detail!.Progress);
        var add = JsonSerializer.Deserialize("""{"result":[{"app_id":"a.b.c","operation":{"type":"remove"},"error":"some_new_code"}]}""", J.AppQueueAddResult)!;
        Assert.Equal("some_new_code", add.Result[0].Error);
    }

    [Fact]
    public async Task Screen_frame_decodes_front_bgr_to_rgba()
    {
        var raw = new byte[3456];
        raw[0] = 1; raw[1] = 2; raw[2] = 3;
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/screen", 200, Convert.ToBase64String(raw) + "\n", "image/bmp");
        var f = await client.Screen.GetFrameAsync(DisplayId.Front);
        Assert.Equal(72, f.Width);
        Assert.Equal(16, f.Height);
        var rgba = f.ToRgba();
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, rgba[..4]);
    }

    [Fact]
    public void Screen_frame_decodes_back_nibbles_low_first()
    {
        var raw = new byte[6400];
        raw[0] = 0xF0;
        var f = new ScreenFrame(DisplayId.Back, 160, 80, raw);
        var rgba = f.ToRgba();
        Assert.Equal(0, rgba[0]);
        Assert.Equal(255, rgba[4]);
    }
}
