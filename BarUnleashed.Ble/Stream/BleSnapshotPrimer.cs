// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using BarUnleashed.Link.Proto;
using BarUnleashed.Link.Proto.Timers;
using BarUnleashed.Link.Screen;
using Google.Protobuf;
using Frames = BarUnleashed.Link.Proto.Frames;
using PJson = BarUnleashed.Link.Proto.Util.Json;

namespace BarUnleashed.Ble.Stream;

/// <summary>
/// The BLE stream never sends a full snapshot (there is no "send all" command on BLE). This builds one State message
/// from ordinary GET requests through the tunnel so StateStreamClient starts with the same values as over WebSocket.
/// Every part is best effort; failures are skipped.
/// </summary>
public sealed class BleSnapshotPrimer
{
    private readonly HttpMessageInvoker _http;
    private readonly Uri _baseAddress;

    public BleSnapshotPrimer(HttpMessageHandler handler, Uri baseAddress)
    {
        _http = new HttpMessageInvoker(handler, disposeHandler: false);
        _baseAddress = baseAddress;
    }

    public bool IncludeScreen { get; init; } = true;

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    public async Task<byte[]?> BuildAsync(CancellationToken cancellationToken)
    {
        var state = new State { Timestamp = (ulong)TimeProvider.GetUtcNow().ToUnixTimeMilliseconds() };

        if (await GetJsonAsync("/api/name", cancellationToken).ConfigureAwait(false) is { } name && Str(name, "name") is { } n)
            state.Updates.Add(new StateUpdate { DeviceName = new DeviceName { Name = n } });

        if (await GetJsonAsync("/api/display/brightness", cancellationToken).ConfigureAwait(false) is { } br && Str(br, "value") is { } bv)
        {
            var b = new Brightness();
            if (bv.Equals("auto", StringComparison.OrdinalIgnoreCase)) b.Automatic = new BrightnessAutomatic();
            else if (uint.TryParse(bv, NumberStyles.None, CultureInfo.InvariantCulture, out var level))
            {
                b.Manual = new BrightnessManual { Brightness = level };
                b.ActualBrightness = level;
            }
            if (b.SettingCase != Brightness.SettingOneofCase.None) state.Updates.Add(new StateUpdate { Brightness = b });
        }

        if (await GetJsonAsync("/api/audio/volume", cancellationToken).ConfigureAwait(false) is { } vol && Int(vol, "volume") is { } v)
            state.Updates.Add(new StateUpdate { AudioVolume = new AudioVolume { Volume = (uint)Math.Clamp(v, 0, 100) } });

        if (await GetJsonAsync("/api/status/power", cancellationToken).ConfigureAwait(false) is { } pw && Str(pw, "state") is { } ps)
        {
            var status = ps.ToLowerInvariant() switch
            {
                "charging" => BatteryStatus.Charging,
                "charged" => BatteryStatus.Charged,
                _ => BatteryStatus.Discharging,
            };
            state.Updates.Add(new StateUpdate
            {
                Power = new Power
                {
                    Known = new PowerState
                    {
                        BatteryStatus = status,
                        BatteryChargePercent = (uint)Math.Max(0, Int(pw, "battery_charge") ?? 0),
                        BatteryVoltageMv = (uint)Math.Max(0, Int(pw, "battery_voltage") ?? 0),
                        BatteryCurrentMa = (int)(Int(pw, "battery_current") ?? 0),
                        UsbVoltageMv = (uint)Math.Max(0, Int(pw, "usb_voltage") ?? 0),
                    },
                },
            });
        }

        if (await GetJsonAsync("/api/time/timezone", cancellationToken).ConfigureAwait(false) is { } tz && Str(tz, "name") is { } tzName)
        {
            state.Updates.Add(new StateUpdate
            {
                Timezone = new Timezone { Name = tzName, Offset = ParseOffset(Str(tz, "offset")), Abbr = Str(tz, "abbr") ?? "" },
            });
        }

        if (await GetTextAsync("/api/busy/snapshot", cancellationToken).ConfigureAwait(false) is { } snap)
            state.Updates.Add(new StateUpdate { Timer = new BarUnleashed.Link.Proto.Timers.Timer { Json = Json(snap) } });

        var profiles = new Profiles();
        foreach (var slot in new[] { "busy", "custom" })
        {
            if (await GetTextAsync("/api/busy/profiles/" + slot, cancellationToken).ConfigureAwait(false) is { } p)
                profiles.Profiles_.Add(new Profile { Name = slot, Json = Json(p) });
        }
        if (profiles.Profiles_.Count > 0) state.Updates.Add(new StateUpdate { TimerProfiles = profiles });

        if (IncludeScreen && await GetTextAsync("/api/screen?display=0", cancellationToken).ConfigureAwait(false) is { } screen)
        {
            try
            {
                var image = ScreenSnapshotDecoder.Decode(screen, DisplayKind.Front);
                var enc = FrameEncoder.Encode(image);
                state.Updates.Add(new StateUpdate
                {
                    Frame = new Frames.Frame
                    {
                        Screen = Frames.Screen.Front,
                        Width = (uint)enc.Width,
                        Height = (uint)enc.Height,
                        Encoding = (Frames.Encoding)(int)enc.Encoding,
                        PixelFormat = (Frames.PixelFormat)(int)enc.PixelFormat,
                        Data = ByteString.CopyFrom(enc.Data),
                    },
                });
            }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException)
            {
            }
        }

        return state.Updates.Count == 0 ? null : state.ToByteArray();
    }

    private static PJson Json(string text) => new() { Compression = BarUnleashed.Link.Proto.Util.Compression.Plain, Data = ByteString.CopyFrom(Encoding.UTF8.GetBytes(text)) };

    private static int ParseOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        text = text.Trim();
        var sign = text.StartsWith('-') ? -1 : 1;
        var body = text.TrimStart('+', '-');
        var parts = body.Split(':');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)) return 0;
        var m = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var mm) ? mm : 0;
        return sign * (h * 60 + m);
    }

    private async Task<string?> GetTextAsync(string path, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseAddress, path));
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private async Task<JsonObject?> GetJsonAsync(string path, CancellationToken ct)
    {
        var text = await GetTextAsync(path, ct).ConfigureAwait(false);
        if (text is null) return null;
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static string? Str(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var v) && v is JsonValue jv
            ? jv.TryGetValue<string>(out var s) ? s : jv.ToJsonString()
            : null;

    private static long? Int(JsonObject o, string key)
    {
        if (!o.TryGetPropertyValue(key, out var v) || v is not JsonValue jv) return null;
        if (jv.TryGetValue<long>(out var l)) return l;
        if (jv.TryGetValue<double>(out var d)) return (long)d;
        if (jv.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }
}
