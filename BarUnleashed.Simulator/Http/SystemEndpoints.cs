// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public static class SystemEndpoints
{
    static readonly Regex AccessKeyNew = new("^[A-Za-z0-9]{4,32}$");
    static readonly Regex AccessKeyOld = new("^[0-9]{4,10}$");

    // Firmware before API 29 takes digits only, 4 to 10.
    static Regex AccessKeyRule(DeviceState s) =>
        Version.TryParse(s.ApiVersion, out var v) && v.Major < 29 ? AccessKeyOld : AccessKeyNew;
    static readonly Regex LogName = new("^[a-zA-Z0-9_-]{1,63}$");

    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/version", "0.3.0", c => Locked(c, s => Reply.Json(new JsonObject { ["api_semver"] = s.ApiVersion })));
        r.Map("GET", "/api/transport", "18.3.0", c => Locked(c, s => Reply.Json(new JsonObject { ["type"] = s.Transport })));

        r.Map("GET", "/api/status", null, c => Locked(c, s => Reply.Json(new JsonObject
        {
            ["device"] = Device(s),
            ["firmware"] = Firmware(s),
            ["system"] = SystemInfo(s),
            ["power"] = Power(s),
        })));
        r.Map("GET", "/api/status/device", "11.0.0", c => Locked(c, s => Reply.Json(Device(s))));
        r.Map("GET", "/api/status/firmware", "11.0.0", c => Locked(c, s => Reply.Json(Firmware(s))));
        r.Map("GET", "/api/status/system", null, c => Locked(c, s => Reply.Json(SystemInfo(s))));
        r.Map("GET", "/api/status/power", null, c => Locked(c, s => Reply.Json(Power(s))));
        r.Map("GET", "/api/status/ws", null, _ => Reply.BadRequest());

        r.Map("POST", "/api/log_dump", "25.0.0", LogDump);

        r.Map("GET", "/api/access", null, c => Locked(c, s => Reply.Json(new JsonObject
        {
            ["mode"] = s.AccessMode,
            ["key_valid"] = s.AccessKey != null && AccessKeyRule(s).IsMatch(s.AccessKey),
        })));
        r.Map("POST", "/api/access", null, SetAccess);
        r.Map("GET", "/api/access/tokens", "27.5.0", c => Locked(c, s =>
            Reply.Json(new JsonObject { ["tokens"] = new JsonArray(s.Tokens.Select(t => (JsonNode)t.ToJson()).ToArray()) })));
        r.Map("POST", "/api/access/tokens", "27.5.0", MintToken);
        r.Map("DELETE", "/api/access/tokens", "27.5.0", c =>
        {
            if (c.ViaMintedToken) return Reply.Error(403, "Forbidden", close: true);
            return Locked(c, s => { s.Tokens.Clear(); return Reply.Ok(); });
        });
        r.Map("DELETE", "/api/access/tokens/{short_id}", "27.5.0", c => Locked(c, s =>
        {
            string id = c.RouteValues["short_id"];
            var t = s.Tokens.FirstOrDefault(x => x.ShortId == id);
            if (t == null) return Reply.Error(404, "Not Found");
            if (c.AuthToken != null && c.AuthToken != t) return Reply.Error(403, "Forbidden", close: true);
            s.Tokens.Remove(t);
            return Reply.Ok();
        }));

        r.Map("GET", "/api/name", "0.3.0", c => Locked(c, s => Reply.Json(new JsonObject { ["name"] = s.Name })));
        r.Map("POST", "/api/name", "0.3.0", SetName);

        r.Map("GET", "/api/time", "0.3.0", c => Locked(c, s => Reply.Json(new JsonObject
        {
            ["timestamp"] = s.LocalNow().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        })));
        r.Map("POST", "/api/time/timestamp", "0.3.0", SetTime);
        r.Map("GET", "/api/time/timezone", "0.3.0", c => Locked(c, s => Reply.Json(s.TimeZone.ToJson())));
        r.Map("POST", "/api/time/timezone", "0.3.0", c => Locked(c, s =>
        {
            var tz = DeviceState.TimeZones.FirstOrDefault(z => z.Name == c.Query("timezone"));
            if (tz == null) return Reply.BadRequest();
            s.TimeZone = tz;
            s.Notify(StateKind.Timezone);
            return Reply.Ok();
        }));
        r.Map("GET", "/api/time/tzlist", "11.0.0", c =>
            Reply.Json(new JsonObject { ["list"] = new JsonArray(DeviceState.TimeZones.Select(z => (JsonNode)z.ToJson()).ToArray()) }));
    }

    public static Reply Locked(ApiContext c, Func<DeviceState, Reply> f)
    {
        lock (c.State.Sync) return f(c.State);
    }

    public static JsonObject Device(DeviceState s) => new()
    {
        ["serial_number"] = s.SerialNumber,
        ["usb_mac"] = s.UsbMac,
        ["wifi_mac"] = s.WifiMac,
        ["ble_mac"] = s.BleMac,
        ["otp_valid"] = true,
        ["otp_model"] = s.OtpModel,
        ["otp_timestamp"] = s.OtpTimestamp,
        ["firmware_security"] = "secure",
    };

    public static JsonObject Firmware(DeviceState s) => new()
    {
        ["version"] = s.FirmwareVersion,
        ["target"] = s.FirmwareTarget,
        ["branch"] = s.FirmwareBranch,
        ["build_date"] = s.FirmwareBuildDate,
        ["commit_hash"] = s.FirmwareCommit,
        ["intercom_version"] = "sim",
        ["nwp_version"] = "0.0.0.0.0.0.0",
        ["matter_version"] = "1.0",
    };

    public static JsonObject SystemInfo(DeviceState s) => new()
    {
        ["api_semver"] = s.ApiVersion,
        ["uptime"] = s.UptimeText(),
        ["boot_time"] = s.BootTimeS,
        ["auto_update_enabled"] = s.Update.AutoEnabled,
    };

    public static JsonObject Power(DeviceState s) => new()
    {
        ["state"] = s.Power.State,
        ["battery_charge"] = s.Power.Charge,
        ["battery_voltage"] = s.Power.VoltageMv,
        ["battery_current"] = s.Power.CurrentMa,
        ["usb_voltage"] = s.Power.UsbMv,
    };

    static Reply LogDump(ApiContext c)
    {
        string? name = c.Query("filename");
        if (name != null && !LogName.IsMatch(name)) return Reply.BadRequest();
        string path = name == null ? "/ext/log.txt" : $"/ext/{name}.txt";
        lock (c.State.Sync)
        {
            var s = c.State;
            string text = $"[sim] log dump at {s.LocalNow():O}\n[sim] uptime {s.UptimeText()}\n[sim] firmware {s.FirmwareVersion} api {s.ApiVersion}\n";
            if (s.Storage.Write(path, System.Text.Encoding.UTF8.GetBytes(text), false) != StorageTree.WriteResult.Ok)
                return Reply.Error(508, "Failed to dump logs.");
            return Reply.Json(new JsonObject { ["result"] = "OK", ["path"] = path });
        }
    }

    static Reply SetAccess(ApiContext c)
    {
        string? mode = c.Query("mode");
        string? key = c.Query("key");
        if (mode is not ("disabled" or "enabled" or "key")) return Reply.BadRequest();
        if (key != null && !AccessKeyRule(c.State).IsMatch(key)) return Reply.BadRequest();
        if (mode == "key" && key == null) return Reply.BadRequest();
        lock (c.State.Sync)
        {
            if (key != null) c.State.AccessKey = key;
            c.State.AccessMode = mode;
        }
        return Reply.Ok();
    }

    static async Task<Reply> MintToken(ApiContext c)
    {
        if (c.ViaMintedToken) return Reply.Error(403, "Forbidden", close: true);
        var body = await c.ReadJsonAsync();
        string? name = body is JsonObject o ? Json.Str(o["name"]) : null;
        if (string.IsNullOrEmpty(name) || name.Length > 63) return Reply.BadRequest();
        lock (c.State.Sync) return Reply.Json(c.State.MintToken(name).ToJson(includeToken: true));
    }

    static async Task<Reply> SetName(ApiContext c)
    {
        var body = await c.ReadJsonAsync();
        if (body is not JsonObject o || o.Count != 1 || !o.ContainsKey("name")) return Reply.BadRequest();
        string? name = Json.Str(o["name"]);
        if (name == null) return Reply.BadRequest();
        if (name.Length == 0) return Reply.BadRequest("Name is empty");
        if (name.Length > 20) return Reply.BadRequest("Name is too long");
        if (name.Any(ch => ch < 0x20 || ch > 0x7E || ch == '`' || ch == '~')) return Reply.BadRequest("Name contains disallowed character");
        if (name.All(ch => ch == ' ')) return Reply.BadRequest("Name consists of only spaces");
        lock (c.State.Sync)
        {
            c.State.Name = name;
            c.State.Notify(StateKind.DeviceName);
        }
        return Reply.Ok();
    }

    static Reply SetTime(ApiContext c)
    {
        string? ts = c.Query("timestamp")?.Replace(' ', '+');
        if (ts == null || !Regex.IsMatch(ts, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")
            || !DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
            return Reply.BadRequest();
        lock (c.State.Sync)
        {
            c.State.ClockOffsetMs = dto.ToUnixTimeMilliseconds() - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        return Reply.Ok();
    }
}
