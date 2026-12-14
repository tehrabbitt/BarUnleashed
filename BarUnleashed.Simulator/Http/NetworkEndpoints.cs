// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public static class NetworkEndpoints
{
    static readonly string[] Securities = ["Open", "WPA", "WPA2", "WEP", "WPA/WPA2", "WPA3", "WPA2/WPA3"];
    static readonly Regex Ipv4 = new(@"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$");

    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/wifi/status", null, c => SystemEndpoints.Locked(c, s => Reply.Json(WifiStatus(s))));
        r.Map("GET", "/api/wifi/networks", null, c => SystemEndpoints.Locked(c, s =>
        {
            if (s.Wifi.State != "disconnected") return Reply.BadRequest("Scan not possible when connected");
            var list = new JsonArray(s.Networks.Take(20).Select(n => (JsonNode)new JsonObject { ["ssid"] = n.Ssid, ["security"] = n.Security, ["rssi"] = n.Rssi }).ToArray());
            return Reply.Json(new JsonObject { ["count"] = list.Count, ["networks"] = list });
        }));
        r.Map("POST", "/api/wifi/connect", null, Connect);
        r.Map("POST", "/api/wifi/disconnect", null, async c =>
        {
            lock (c.State.Sync)
            {
                if (c.State.Wifi.State == "disconnected") return Reply.BadRequest("Already disconnected");
                c.State.Wifi.State = "disconnecting";
                c.State.Notify(StateKind.Wifi);
            }
            await Task.Delay(300);
            lock (c.State.Sync)
            {
                c.State.SetWifiDisconnected();
                c.State.Notify(StateKind.Wifi);
            }
            return Reply.Ok();
        });

        r.Map("GET", "/api/ble/status", "0.3.0", c => SystemEndpoints.Locked(c, s =>
        {
            var o = new JsonObject { ["status"] = s.BleStatus };
            if (s.BleStatus == "connected" && s.BleRemoteAddress != null) o["address"] = s.BleRemoteAddress;
            return Reply.Json(o);
        }));
        r.Map("POST", "/api/ble/enable", null, c => SystemEndpoints.Locked(c, s =>
        {
            if (s.BleStatus == "disabled") s.BleStatus = s.BleBonded ? "connectable" : "enabled";
            s.Notify(StateKind.Ble);
            return Reply.Ok();
        }));
        r.Map("POST", "/api/ble/disable", null, c => SystemEndpoints.Locked(c, s =>
        {
            s.BleStatus = "disabled";
            s.BleRemoteAddress = null;
            s.Notify(StateKind.Ble);
            return Reply.Ok();
        }));
        r.Map("DELETE", "/api/ble/pairing", "1.0.0", c => SystemEndpoints.Locked(c, s =>
        {
            s.BleBonded = false;
            s.BleRemoteAddress = null;
            if (s.BleStatus is "connectable" or "connected") s.BleStatus = "enabled";
            s.Notify(StateKind.Ble);
            return Reply.Ok();
        }));

        r.Map("GET", "/api/smart_home/pairing", "18.3.0", c => SystemEndpoints.Locked(c, s =>
        {
            var st = new JsonObject { ["value"] = s.MatterStatus };
            if (s.MatterStatusTimestampS != null) st["timestamp"] = s.MatterStatusTimestampS;
            return Reply.Json(new JsonObject { ["fabric_count"] = s.MatterFabricCount, ["latest_pairing_status"] = st });
        }));
        r.Map("POST", "/api/smart_home/pairing", "18.3.0", c => SystemEndpoints.Locked(c, s =>
        {
            long until = s.NowMs + 15 * 60_000;
            s.MatterWindowUntilMs = until;
            s.MatterStatus = "started";
            s.MatterStatusTimestampS = s.NowMs / 1000;
            s.Notify(StateKind.Matter);
            return Reply.Json(new JsonObject
            {
                ["available_until"] = until.ToString(),
                ["qr_code"] = "MT:SIM00000000000000000",
                ["manual_code"] = "0000-000-0001",
            });
        }));
        r.Map("DELETE", "/api/smart_home/pairing", "18.3.0", c => SystemEndpoints.Locked(c, s =>
        {
            s.MatterFabricCount = 0;
            s.MatterStatus = "never_started";
            s.MatterStatusTimestampS = null;
            s.MatterWindowUntilMs = null;
            s.Notify(StateKind.Matter);
            _ = Task.Run(async () =>
            {
                await Task.Delay(200);
                lock (s.Sync) s.BeginReboot();
            });
            return Reply.Ok();
        }));
        r.Map("GET", "/api/smart_home/switch", "18.3.0", c => SystemEndpoints.Locked(c, s => Reply.Json(new JsonObject { ["state"] = s.SmartSwitchState })));
        r.Map("POST", "/api/smart_home/switch", "18.3.0", async c =>
        {
            if (await c.ReadJsonAsync() is not JsonObject o) return Reply.BadRequest();
            bool hasState = Json.TryBool(o["state"], out bool state);
            string? startup = Json.Str(o["startup"]);
            bool hasStartup = startup is "off" or "on" or "toggle" or "last";
            if (!hasState && !hasStartup) return Reply.BadRequest();
            lock (c.State.Sync)
            {
                if (hasState) c.State.SmartSwitchState = state;
                if (hasStartup) c.State.SmartSwitchStartup = startup!;
            }
            return Reply.Ok();
        });
    }

    public static JsonObject WifiStatus(DeviceState s)
    {
        var w = s.Wifi;
        var o = new JsonObject { ["state"] = w.State };
        if (w.State == "connected")
        {
            o["ssid"] = w.Ssid;
            o["bssid"] = w.Bssid;
            o["channel"] = w.Channel;
            o["rssi"] = w.Rssi;
            o["security"] = w.Security;
            o["ip_config"] = new JsonObject { ["ip_method"] = w.IpMethod, ["ip_type"] = "ipv4", ["address"] = w.Address };
        }
        return o;
    }

    static bool IsIp(string? s) => s != null && Ipv4.Match(s) is { Success: true } m && m.Groups.Values.Skip(1).All(g => int.Parse(g.Value) <= 255);

    static async Task<Reply> Connect(ApiContext c)
    {
        if (await c.ReadJsonAsync() is not JsonObject o) return Reply.BadRequest();
        foreach (var k in new[] { "ssid", "password", "security", "ip_config" })
            if (!o.ContainsKey(k)) return Reply.BadRequest($"Key {k} is missing");
        string? ssid = Json.Str(o["ssid"]);
        string? password = Json.Str(o["password"]);
        if (ssid == null || password == null) return Reply.BadRequest();
        if (ssid.Length == 0) return Reply.BadRequest("ssid must not be empty");
        string? security = Json.Str(o["security"]);
        if (security == null || !Securities.Contains(security)) return Reply.BadRequest($"{security ?? o["security"]?.ToJsonString()} is not valid security mode");
        if (o["ip_config"] is not JsonObject ip || Json.Str(ip["ip_method"]) is not ("dhcp" or "static")) return Reply.BadRequest("ip_config is missing");
        string method = Json.Str(ip["ip_method"])!;
        string? address = null, mask = null, gateway = null;
        if (method == "static")
        {
            foreach (var k in new[] { "address", "mask", "gateway" })
                if (!ip.ContainsKey(k)) return Reply.BadRequest($"Key {k} is missing");
            address = Json.Str(ip["address"]); mask = Json.Str(ip["mask"]); gateway = Json.Str(ip["gateway"]);
            if (!IsIp(address) || !IsIp(mask) || !IsIp(gateway)) return Reply.BadRequest();
        }

        FakeNetwork? net;
        lock (c.State.Sync)
        {
            var s = c.State;
            if (s.Wifi.State != "disconnected") return Reply.BadRequest("Already connected");
            net = s.Networks.FirstOrDefault(n => n.Ssid == ssid);
            s.Wifi.State = "connecting";
            s.Wifi.Ssid = ssid;
            s.Notify(StateKind.Wifi);
        }
        await Task.Delay(1200);
        lock (c.State.Sync)
        {
            var s = c.State;
            string? error = null;
            if (net == null) error = "Access point not found";
            else if (net.Password != null && net.Password != password) error = "Authentication failed";
            if (error != null)
            {
                s.SetWifiDisconnected();
                s.Notify(StateKind.Wifi);
                return Reply.BadRequest(error);
            }
            s.SetWifiConnected(net!, method, address, mask, gateway);
            s.Notify(StateKind.Wifi);
            return Reply.Ok();
        }
    }
}
