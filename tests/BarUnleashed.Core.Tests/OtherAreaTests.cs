// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Capabilities;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Firmware;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Settings;

namespace BarUnleashed.Core.Tests;

public class CapabilityTests
{
    [Fact]
    public void Version_parsing_is_lenient_and_ordered()
    {
        Assert.Equal(new ApiVersion(29, 1, 0), ApiVersion.Parse("29.1.0"));
        Assert.Equal(new ApiVersion(27, 0, 0), ApiVersion.Parse("v27"));
        Assert.Equal(new ApiVersion(18, 3, 1), ApiVersion.Parse("18.3.1-rc2"));
        Assert.False(ApiVersion.TryParse("abc", out _));
        Assert.True(ApiVersion.Parse("11.0.0") < ApiVersion.Parse("11.0.1"));
        Assert.True(ApiVersion.Parse("27.14.0") > ApiVersion.Parse("27.5.0"));
    }

    [Fact]
    public void Old_firmware_hides_newer_features()
    {
        var caps = DeviceCapabilities.FromVersion("11.0.0");
        Assert.True(caps.TimerProfiles);
        Assert.True(caps.TimerSnapshot);
        Assert.True(caps.AutoUpdate);
        Assert.False(caps.SmartHome);
        Assert.False(caps.Transport);
        Assert.False(caps.AccessTokens);
        Assert.False(caps.LogDump);
        Assert.False(caps.AccountBackend);
        Assert.Equal(EndpointSupport.Unsupported, caps.AppQueue);
        Assert.True(caps.IsSupported("GET", "/api/name"));
        Assert.True(caps.IsSupported("GET", "/api/display/brightness"));
    }

    [Fact]
    public void Analysed_firmware_supports_everything()
    {
        var caps = DeviceCapabilities.FromVersion("29.1.0");
        Assert.All(ApiEndpoints.All, e => Assert.Equal(EndpointSupport.Supported, caps.Support(e)));
        Assert.False(caps.IsNewerMajorThanAnalysed);
        Assert.True(DeviceCapabilities.FromVersion("30.0.0").IsNewerMajorThanAnalysed);
    }

    [Fact]
    public void App_queue_between_known_versions_needs_probe()
    {
        var caps = DeviceCapabilities.FromVersion("28.2.0");
        Assert.Equal(EndpointSupport.Unknown, caps.AppQueue);
        Assert.True(caps.MayBeSupported("GET", "/api/apps/running"));
        Assert.Equal(EndpointSupport.Supported, (caps with { AppQueueProbe = true }).AppQueue);
        Assert.Equal(EndpointSupport.Unsupported, (caps with { AppQueueProbe = false }).AppQueue);
    }

    [Fact]
    public void Unknown_version_reports_unknown_for_versioned_endpoints_only()
    {
        var caps = DeviceCapabilities.FromVersion("garbage");
        Assert.Null(caps.Version);
        Assert.Equal(EndpointSupport.Unknown, caps.Support("GET", "/api/access/tokens"));
        Assert.Equal(EndpointSupport.Supported, caps.Support("GET", "/api/status"));
    }

    [Fact]
    public async Task Detect_probes_app_queue_when_version_is_inconclusive()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/version", "{\"api_semver\":\"28.0.0\"}");
        handler.On("GET", "/api/apps/queue", 400, "{\"error\":\"Bad Request\"}");
        var caps = await CapabilityProbe.DetectAsync(client);
        Assert.Equal(EndpointSupport.Unsupported, caps.AppQueue);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Detect_does_not_probe_when_version_is_conclusive()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/version", "{\"api_semver\":\"29.1.0\"}");
        var caps = await CapabilityProbe.DetectAsync(client);
        Assert.Equal(EndpointSupport.Supported, caps.AppQueue);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Probe_treats_handler_errors_as_present()
    {
        var (client, handler) = TestClient.Create();
        handler.On("GET", "/api/apps/queue", 503, "{\"error\":\"Service unavailable\"}");
        Assert.True(await CapabilityProbe.ProbeAppQueueAsync(client));
    }

    [Fact]
    public void Endpoint_table_flags()
    {
        Assert.Equal(ApiAuth.None, ApiEndpoints.Get("GET", "/api/version").Auth);
        Assert.Equal(ApiAuth.NotWithMintedToken, ApiEndpoints.Get("POST", "/api/access/tokens").Auth);
        Assert.True(ApiEndpoints.Get("POST", "/api/update").IsUpload);
        Assert.True(ApiEndpoints.Get("POST", "/api/wifi/connect").LocalOnly);
        Assert.True(ApiEndpoints.Get("GET", "/api/status/ws").IsWebSocket);
        Assert.Equal(4, ApiEndpoints.All.Count(e => e.IsUpload));
    }
}

public class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bbcore-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class XorProtector : ISecretProtector
    {
        public bool IsAvailable => true;
        public string Scheme => "test-xor";
        public byte[] Protect(byte[] p) => p.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] d) => d.Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    [Fact]
    public void Round_trip_devices_preferences_and_token()
    {
        var store = new SettingsStore(FilePath, new XorProtector());
        store.Load();
        var dev = store.GetOrAddDevice("FAKESERIAL01");
        dev.Name = "Desk";
        dev.LastHost = "10.0.4.20";
        dev.LastTransport = TransportType.Usb;
        dev.LastSeen = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
        store.Current.LastDeviceSerial = "FAKESERIAL01";
        store.Current.Preferences.AdvancedMode = true;
        store.Current.Preferences.Extra["window"] = "100,100";
        store.SetApiToken("FAKESERIAL01", "FakeToken0000000000000000000000x", "FakeToke");
        store.Save();

        var json = File.ReadAllText(FilePath);
        Assert.DoesNotContain("FakeToken0000000000000000000000x", json);
        Assert.Contains("\"last_transport\": \"usb\"", json);

        var again = new SettingsStore(FilePath, new XorProtector());
        var s = again.Load();
        Assert.Equal("FAKESERIAL01", s.LastDeviceSerial);
        Assert.True(s.Preferences.AdvancedMode);
        Assert.Equal("100,100", s.Preferences.Extra["window"]);
        var d = again.FindDevice("fakeserial01")!;
        Assert.Equal("Desk", d.Name);
        Assert.Equal(TransportType.Usb, d.LastTransport);
        Assert.Equal("FakeToke", d.TokenShortId);
        Assert.Equal("FakeToken0000000000000000000000x", again.GetApiToken("FAKESERIAL01"));
    }

    [Fact]
    public void Refusing_protector_never_stores_plaintext()
    {
        var store = new SettingsStore(FilePath, new PlaintextRefusingSecretProtector());
        store.Load();
        Assert.False(store.CanStoreSecrets);
        Assert.Throws<SecretProtectionUnavailableException>(() => store.SetApiToken("FAKESERIAL01", "FakeToken0000"));
        store.Save();
        Assert.DoesNotContain("FakeToken0000", File.ReadAllText(FilePath));
        Assert.Null(store.GetApiToken("FAKESERIAL01"));
    }

    [Fact]
    public void Token_from_other_scheme_is_not_returned()
    {
        var store = new SettingsStore(FilePath, new XorProtector());
        store.Load();
        store.SetApiToken("FAKESERIAL01", "FakeToken0000");
        store.Save();
        var other = new SettingsStore(FilePath, new PlaintextRefusingSecretProtector());
        other.Load();
        Assert.Null(other.GetApiToken("FAKESERIAL01"));
    }

    [Fact]
    public void Clearing_token_and_removing_device()
    {
        var store = new SettingsStore(FilePath, new XorProtector());
        store.Load();
        store.SetApiToken("FAKESERIAL01", "FakeToken0000", "FakeToke");
        store.SetApiToken("FAKESERIAL01", null);
        Assert.Null(store.FindDevice("FAKESERIAL01")!.ApiToken);
        store.Current.LastDeviceSerial = "FAKESERIAL01";
        Assert.True(store.RemoveDevice("FAKESERIAL01"));
        Assert.Null(store.Current.LastDeviceSerial);
        Assert.False(store.RemoveDevice("FAKESERIAL01"));
    }

    [Fact]
    public void Missing_file_gives_defaults_and_corrupt_file_is_moved_aside()
    {
        var store = new SettingsStore(FilePath, new XorProtector());
        Assert.Empty(store.Load().Devices);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        Assert.Empty(store.Load().Devices);
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public void Default_path_is_next_to_the_executable()
    {
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, SettingsStore.DefaultFileName), SettingsStore.DefaultPath);
        if (!OperatingSystem.IsWindows())
            Assert.IsType<PlaintextRefusingSecretProtector>(SecretProtectors.CreateDefault());
    }
}

public class DrawTests
{
    [Fact]
    public void Png_encoder_writes_valid_structure_and_pixels()
    {
        var img = PixelBuffer.ForDisplay(DisplayTarget.Front);
        img.SetPixel(0, 0, 255, 0, 0);
        img.SetPixel(71, 15, 0, 0, 255, 128);
        var png = PngEncoder.Encode(img);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(72, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
        Assert.Equal(16, png[23]);
        Assert.Equal(6, png[25]);

        var (chunks, idat) = ReadChunks(png);
        Assert.Equal(["IHDR", "IDAT", "IEND"], chunks);
        using var z = new ZLibStream(new MemoryStream(idat), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        Assert.Equal((72 * 4 + 1) * 16, bytes.Length);
        Assert.Equal(new byte[] { 0, 255, 0, 0, 255 }, bytes[..5]);
        Assert.Equal(new byte[] { 0, 0, 255, 128 }, bytes[^4..]);
    }

    private static (List<string> Types, byte[] Idat) ReadChunks(byte[] png)
    {
        var types = new List<string>();
        var idat = Array.Empty<byte>();
        var o = 8;
        while (o < png.Length)
        {
            var len = (png[o] << 24) | (png[o + 1] << 16) | (png[o + 2] << 8) | png[o + 3];
            var type = Encoding.ASCII.GetString(png, o + 4, 4);
            var data = png[(o + 8)..(o + 8 + len)];
            var crc = (uint)((png[o + 8 + len] << 24) | (png[o + 9 + len] << 16) | (png[o + 10 + len] << 8) | png[o + 11 + len]);
            Assert.Equal(PngEncoder.Crc32(Encoding.ASCII.GetBytes(type), data), crc);
            types.Add(type);
            if (type == "IDAT") idat = data;
            o += 12 + len;
        }
        return (types, idat);
    }

    [Fact]
    public void Png_grey_mode_for_back_display()
    {
        var img = PixelBuffer.ForDisplay(DisplayTarget.Back);
        Assert.Equal(160, img.Width);
        var png = PngEncoder.Encode(img, PngEncoder.ColorMode.Grey);
        Assert.Equal(0, png[25]);
    }

    [Fact]
    public void Xpm_encoder_builds_palette_and_transparency()
    {
        var img = new PixelBuffer(3, 2);
        img.SetPixel(0, 0, 255, 255, 255);
        img.SetPixel(1, 0, 255, 0, 0);
        img.SetPixel(2, 1, 255, 255, 255);
        var xpm = XpmEncoder.Encode(img);
        var lines = xpm.Split('\n');
        Assert.Equal("! XPM2", lines[0]);
        Assert.Equal("3 2 3 1", lines[1]);
        Assert.Contains("  c None", lines);
        Assert.Contains("a c #FFFFFF", lines);
        Assert.Contains("b c #FF0000", lines);
        Assert.Equal("ab ", lines[^2]);
        Assert.Equal("  a", lines[^1]);
    }

    [Fact]
    public void Xpm_encoder_rejects_too_many_colours()
    {
        var img = new PixelBuffer(40, 1);
        for (var x = 0; x < 40; x++) img.SetPixel(x, 0, (byte)x, 0, 0);
        Assert.Throws<InvalidOperationException>(() => XpmEncoder.Encode(img));
    }

    [Fact]
    public void Draw_request_validation_reports_problems()
    {
        var req = new DrawRequest
        {
            ApplicationName = "bad name!",
            Priority = 0,
            LedNotificationColor = "#FFF",
            Elements =
            [
                new TextElement { Id = "t", Text = "café", Font = DrawFont.Unknown, Timeout = 5, DisplayUntil = "1" },
                new ImageElement { Id = "i" },
                new RectangleElement { Id = "r", Width = 0, Height = 1, FillColors = ["#1", "#2", "#3"] },
            ],
        };
        var e = req.Validate();
        Assert.Contains(e, x => x.StartsWith("application_name"));
        Assert.Contains(e, x => x.StartsWith("priority"));
        Assert.Contains(e, x => x.StartsWith("led_notification_color"));
        Assert.Contains("elements[0].text must be printable ASCII.", e);
        Assert.Contains("elements[0].font is required.", e);
        Assert.Contains("elements[0].timeout and display_until are mutually exclusive.", e);
        Assert.Contains("elements[1].exactly one of path or stock_path is required.", e);
        Assert.Contains("elements[2].width must be >= 1.", e);
        Assert.Contains("elements[2].fill_colors must have 1 or 2 colours.", e);
        Assert.Contains(new DrawRequest { ApplicationName = "a" }.Validate(), x => x.StartsWith("elements must"));
    }

    [Fact]
    public async Task Status_publisher_uploads_png_then_draws_image()
    {
        var (client, handler) = TestClient.Create();
        var img = PixelBuffer.ForDisplay(DisplayTarget.Front);
        var req = await StatusImagePublisher.ShowAsync(client, img, new StatusImageOptions { Priority = 55 });
        Assert.Equal(2, handler.Requests.Count);
        var upload = handler.Requests[0];
        Assert.Equal("/api/assets/upload?application_name=busybar_win&file=status.png", upload.PathAndQuery);
        Assert.Equal(0x89, upload.Body![0]);
        var draw = handler.Requests[1];
        Assert.Equal("/api/display/draw", draw.Path);
        Assert.Contains("\"path\":\"status.png\"", draw.BodyText);
        Assert.Contains("\"priority\":55", draw.BodyText);
        Assert.Contains("\"timeout\":0", draw.BodyText);
        Assert.Empty(req.Validate());
    }

    [Fact]
    public async Task Status_publisher_rejects_oversize_image()
    {
        var (client, _) = TestClient.Create();
        await Assert.ThrowsAsync<ArgumentException>(() => StatusImagePublisher.ShowAsync(client, new PixelBuffer(73, 16)));
    }

    [Fact]
    public void Geometry_constants()
    {
        Assert.Equal(3456, DisplayGeometry.FrontFrameBytes);
        Assert.Equal(6400, DisplayGeometry.BackFrameBytes);
        Assert.Equal((160, 80), DisplayGeometry.SizeOf(DisplayId.Back));
        Assert.Equal(11, DisplayGeometry.FontHeight(DrawFont.Global));
    }

    [Fact]
    public void Pixel_buffer_from_frame()
    {
        var raw = new byte[3456];
        raw[3] = 10; raw[4] = 20; raw[5] = 30;
        var buf = PixelBuffer.FromFrame(new ScreenFrame(DisplayId.Front, 72, 16, raw));
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), buf.GetPixel(1, 0));
    }
}

public class FirmwareTests
{
    [Fact]
    public async Task Sha256_verification()
    {
        var data = Encoding.ASCII.GetBytes("bundle");
        var hex = Convert.ToHexStringLower(SHA256.HashData(data));
        Assert.True(await FirmwareFile.VerifySha256Async(new MemoryStream(data), hex.ToUpperInvariant()));
        Assert.False(await FirmwareFile.VerifySha256Async(new MemoryStream(data), new string('0', 64)));
    }

    [Fact]
    public void Preflight_battery_gate()
    {
        var low = UpdatePreflight.Evaluate(new UpdateStatus { Install = new UpdateInstallState { IsAllowed = false } }, new StatusPower { BatteryCharge = 39 });
        Assert.False(low.CanUpdate);
        Assert.Single(low.Blockers);
        Assert.True(UpdatePreflight.Evaluate(new UpdateStatus { Install = new UpdateInstallState { IsAllowed = true } }, new StatusPower { BatteryCharge = 40 }).CanUpdate);
        Assert.False(UpdatePreflight.Evaluate(new UpdateStatus { Install = new UpdateInstallState { IsAllowed = false } }, new StatusPower { BatteryCharge = 90 }).CanUpdate);
    }

    [Fact]
    public void Directory_selection_follows_vendor_rule()
    {
        var dir = FirmwareDirectory.Parse("""
            {"channels":[{"id":"release","title":"Release","versions":[
              {"version":"1.0.0","timestamp":100,"files":[{"url":"https://example.invalid/a","target":"f21","type":"update_signed_tgz","sha256":"aa"}]},
              {"version":"1.1.0","timestamp":200,"files":[{"url":"https://example.invalid/b","target":"f22","type":"update_signed_tgz","sha256":"bb"},
                                                         {"url":"https://example.invalid/c","target":"f21","type":"update_tgz","sha256":"cc"}]}]},
             {"id":"development","versions":[]}]}
            """);
        var sel = dir.SelectLatest(21)!;
        Assert.Equal("1.0.0", sel.Version.Version);
        Assert.Equal("aa", sel.File.Sha256);
        Assert.Equal("1.1.0", dir.SelectLatest(22)!.Version.Version);
        Assert.Null(dir.SelectLatest(21, "development"));
    }

    [Fact]
    public async Task Push_update_verifies_uploads_and_detects_reboot()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/update/status", "{\"install\":{\"is_allowed\":true,\"event\":\"none\",\"action\":\"none\",\"status\":\"ok\"}}");
        handler.Json("GET", "/api/status/power", "{\"state\":\"charging\",\"battery_charge\":80}");
        handler.Sequence("GET", "/api/status/system",
            () => FakeHandler.Response(200, "{\"boot_time\":1000}"),
            () => FakeHandler.Response(503, "{\"error\":\"Failed to get status\"}"),
            () => FakeHandler.Response(200, "{\"boot_time\":2000}"));
        handler.Json("POST", "/api/update", "{\"result\":\"OK\",\"message\":\"Update accepted. System will reboot.\"}");
        var data = new byte[1234];
        var hex = Convert.ToHexStringLower(SHA256.HashData(data));
        var updater = new FirmwareUpdater(client, new FirmwareUpdateOptions { PollInterval = TimeSpan.FromMilliseconds(1) });
        var stages = new List<FirmwareUpdateStage>();
        var result = await updater.PushAsync(new MemoryStream(data), data.Length, hex, new SyncProgress(p => stages.Add(p.Stage)));
        Assert.Equal(1000, result.PreviousBootTime);
        Assert.Equal(2000, result.After!.BootTime);
        Assert.Equal(FirmwareUploadOutcome.Accepted, result.UploadOutcome);
        Assert.Equal(1234, handler.Requests.Single(r => r.Path == "/api/update").Body!.Length);
        Assert.Contains(FirmwareUpdateStage.Verifying, stages);
        Assert.Contains(FirmwareUpdateStage.Uploading, stages);
        Assert.Equal(FirmwareUpdateStage.Completed, stages[^1]);
    }

    [Fact]
    public async Task Push_update_refuses_hash_mismatch_before_sending()
    {
        var (client, handler) = TestClient.Create();
        var updater = new FirmwareUpdater(client);
        await Assert.ThrowsAsync<FirmwareUpdateException>(() => updater.PushAsync(new MemoryStream(new byte[10]), 10, new string('0', 64)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Push_update_refuses_low_battery()
    {
        var (client, handler) = TestClient.Create();
        handler.Json("GET", "/api/update/status", "{\"install\":{\"is_allowed\":false}}");
        handler.Json("GET", "/api/status/power", "{\"battery_charge\":12}");
        var updater = new FirmwareUpdater(client);
        var ex = await Assert.ThrowsAsync<FirmwareUpdateException>(() => updater.PushAsync(new MemoryStream(new byte[10]), 10));
        Assert.Contains("40 %", ex.Message);
        Assert.DoesNotContain(handler.Requests, r => r.Path == "/api/update");
    }

    [Fact]
    public void Reboot_detection_by_boot_time()
    {
        Assert.True(RebootDetector.HasRebooted(1000, new StatusSystem { BootTime = 1001 }));
        Assert.False(RebootDetector.HasRebooted(1000, new StatusSystem { BootTime = 1000 }));
        Assert.False(RebootDetector.HasRebooted(1000, new StatusSystem()));
    }

    private sealed class SyncProgress(Action<FirmwareUpdateProgress> a) : IProgress<FirmwareUpdateProgress>
    {
        public void Report(FirmwareUpdateProgress value) => a(value);
    }
}
