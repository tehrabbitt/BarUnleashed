// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace BarUnleashed.Simulator;

public enum StateKind
{
    DeviceName, Power, Brightness, AudioVolume, Wifi, UpdateState, UpdateCheck, Timezone,
    Matter, Timer, Ble, AutoUpdate, TimerProfiles, AppsState,
}

public sealed record TimeZoneEntry(string Name, int OffsetMinutes, string Abbr)
{
    public string OffsetText => $"{(OffsetMinutes < 0 ? "-" : "+")}{Math.Abs(OffsetMinutes) / 60:00}:{Math.Abs(OffsetMinutes) % 60:00}";
    public JsonObject ToJson() => new() { ["name"] = Name, ["offset"] = OffsetText, ["abbr"] = Abbr };
}

public sealed class PowerInfo
{
    public string State { get; set; } = "charging";
    public int Charge { get; set; } = 85;
    public int VoltageMv { get; set; } = 4080;
    public int CurrentMa { get; set; } = 320;
    public int UsbMv { get; set; } = 5010;
}

public sealed record FakeNetwork(string Ssid, string Security, int Rssi, string? Password, string Bssid, int Channel);

public sealed class WifiInfo
{
    public string State { get; set; } = "disconnected";
    public string Ssid { get; set; } = "";
    public string Bssid { get; set; } = "";
    public int Channel { get; set; }
    public int Rssi { get; set; }
    public string Security { get; set; } = "WPA2";
    public string IpMethod { get; set; } = "dhcp";
    public string Address { get; set; } = "";
    public string Mask { get; set; } = "255.255.255.0";
    public string Gateway { get; set; } = "";
}

public sealed class ApiToken
{
    public required string Token { get; init; }
    public required string Name { get; init; }
    public long CreatedAt { get; init; }
    public long LastUsedAt { get; set; }
    public string ShortId => Token[..8];
    public string DisplayId => Token[..8] + "…" + Token[^6..];

    public JsonObject ToJson(bool includeToken = false)
    {
        var o = new JsonObject
        {
            ["short_id"] = ShortId,
            ["display_id"] = DisplayId,
            ["name"] = Name,
            ["created_at"] = CreatedAt.ToString(),
            ["last_used_at"] = LastUsedAt.ToString(),
        };
        if (includeToken) o["token"] = Token;
        return o;
    }
}

public sealed class AppEntry
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string Version { get; set; }
    public string ApiVersion { get; set; } = "20.0.0";
    public string Author { get; set; } = "BusyBar Simulator";
    public string Description { get; set; } = "";
    public string IconPath { get; set; } = "/ext/apps_assets/shared/images/unknown_app_front_8x8.image";
    public bool IsDebug { get; set; }
    public int SettingsVersion { get; set; }
    public JsonObject? SettingsDefaults { get; set; }
    public JsonObject? SettingsValues { get; set; }

    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["version"] = Version,
        ["api_version"] = ApiVersion,
        ["author"] = Author,
        ["description"] = Description,
        ["is_debug"] = IsDebug,
        ["icon_path"] = IconPath,
    };
}

public sealed class StagedApp
{
    public required AppEntry Info { get; init; }
    public required Dictionary<string, byte[]> Files { get; init; }
}

public sealed class QueueItem
{
    public required uint ItemId { get; init; }
    public required string AppId { get; init; }
    public required string Type { get; init; }
    public string? Version { get; init; }
    public string Status { get; set; } = "pending";
    public string? Step { get; set; }
    public int? Progress { get; set; }
    public long StartedAtMs { get; set; }

    public JsonObject ToJson()
    {
        var op = new JsonObject { ["type"] = Type };
        if (Version != null) op["version"] = Version;
        var o = new JsonObject { ["item_id"] = ItemId, ["app_id"] = AppId, ["operation"] = op, ["status"] = Status };
        if (Step != null)
        {
            var d = new JsonObject { ["step"] = Step };
            if (Progress != null) d["progress"] = Progress;
            o["detail"] = d;
        }
        return o;
    }
}

public sealed record InputLogEntry(long TimestampMs, string Key);

public sealed class DeviceState
{
    public object Sync { get; } = new();
    public SimulatorOptions Options { get; }

    public event Action<StateKind>? Changed;
    public event Action<BSBState.StateUpdate>? Sequential;
    public event Action? Rebooting;

    public string SerialNumber { get; } = "SIM0000000000001";
    public string UsbMac { get; } = "02:00:00:00:00:01";
    public string WifiMac { get; } = "02:00:00:00:00:02";
    public string BleMac { get; } = "02:00:00:00:00:03";
    public string OtpModel { get; } = "BB.1";
    public long OtpTimestamp { get; } = 1767225600;

    public string ApiVersion { get; set; } = "29.1.0";
    public string Transport { get; set; } = "usb";
    public string Name { get; set; } = "BUSY Bar SIM";

    public string FirmwareVersion { get; set; } = "1.1.1";
    public int FirmwareTarget { get; } = 22;
    public string FirmwareBranch { get; } = "sim";
    public string FirmwareBuildDate { get; } = "2026-12-01";
    public string FirmwareCommit { get; } = "0000000000sim";

    public bool BrightnessAuto { get; set; } = true;
    public int Brightness { get; set; } = 60;
    public int ActualBrightness => BrightnessAuto ? 42 : Brightness;
    public int Volume { get; set; } = 50;

    public long ClockOffsetMs { get; set; }
    public long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ClockOffsetMs;
    public TimeZoneEntry TimeZone { get; set; }
    public static readonly IReadOnlyList<TimeZoneEntry> TimeZones =
    [
        new("UTC", 0, "UTC"),
        new("London", 0, "GMT"),
        new("Berlin", 60, "CET"),
        new("Helsinki", 120, "EET"),
        new("Moscow", 180, "MSK"),
        new("Dubai", 240, "GST"),
        new("Bangalore", 330, "IST"),
        new("Singapore", 480, "SGT"),
        new("Tokyo", 540, "JST"),
        new("Sydney", 600, "AEST"),
        new("Sao Paulo", -180, "BRT"),
        new("New York", -300, "EST"),
        new("Chicago", -360, "CST"),
        new("Denver", -420, "MST"),
        new("Los Angeles", -480, "PST"),
    ];

    public DateTimeOffset LocalNow() =>
        DateTimeOffset.FromUnixTimeMilliseconds(NowMs).ToOffset(TimeSpan.FromMinutes(TimeZone.OffsetMinutes));

    public long BootTimeS { get; private set; }
    readonly Stopwatch _uptime = Stopwatch.StartNew();
    public TimeSpan Uptime => _uptime.Elapsed;
    long _rebootUntilTicks;
    string? _pendingFirmwareVersion;
    public bool IsRebooting => Environment.TickCount64 < _rebootUntilTicks;
    public int RebootCount { get; private set; }

    public PowerInfo Power { get; } = new();
    long _nextPowerDriftMs;

    public string AccessMode { get; set; } = "disabled";
    public string? AccessKey { get; set; }
    public List<ApiToken> Tokens { get; } = [];

    public WifiInfo Wifi { get; } = new();
    public List<FakeNetwork> Networks { get; } =
    [
        new("SIM-Network", "WPA2", -48, "simulator", "02:00:00:00:10:01", 6),
        new("SIM-Office", "WPA2/WPA3", -61, "password123", "02:00:00:00:10:02", 11),
        new("SIM-Guest", "Open", -70, null, "02:00:00:00:10:03", 1),
        new("SIM-Legacy", "WEP", -82, "abcde", "02:00:00:00:10:04", 3),
        new("SIM-Modern", "WPA3", -55, "simulator3", "02:00:00:00:10:05", 9),
    ];

    public string BleStatus { get; set; } = "enabled";
    public bool BleBonded { get; set; }
    public string? BleRemoteAddress { get; set; }

    public int MatterFabricCount { get; set; }
    public string MatterStatus { get; set; } = "never_started";
    public long? MatterStatusTimestampS { get; set; }
    public long? MatterWindowUntilMs { get; set; }
    public bool SmartSwitchState { get; set; }
    public string SmartSwitchStartup { get; set; } = "last";

    public UpdateEngine Update { get; }

    public bool AccountLinked { get; set; }
    public string AccountBackendUrl { get; set; } = "mqtts://broker.sim.invalid:8883";
    public string AccountCertType { get; set; } = "default";
    public bool AccountIgnoreCert { get; set; }

    public List<AppEntry> Apps { get; } = [];
    public string? RunningAppId { get; set; }
    public Dictionary<long, StagedApp> StagedApps { get; } = [];
    public List<QueueItem> Queue { get; } = [];
    uint _nextQueueId = 1;

    public StorageTree Storage { get; }
    public DrawState Draw { get; } = new();
    public List<InputLogEntry> InputLog { get; } = [];
    public string Mode { get; set; } = "busy";

    public string? AudioPlaying { get; set; }
    public long AudioUntilMs { get; set; }
    public int SoundEffectsPlayed { get; set; }

    public TimerSnapshot Timer { get; private set; }
    public long LastSnapshotTimestampMs { get; private set; }
    public TimerProfile BusyProfile { get; private set; }
    public TimerProfile CustomProfile { get; private set; }

    public DeviceState(SimulatorOptions options)
    {
        Options = options;
        Storage = new StorageTree(options.StorageCapacityBytes);
        Update = new UpdateEngine(this);
        TimeZone = TimeZones[0];
        long now = NowMs;
        BootTimeS = now / 1000;
        Timer = TimerSnapshot.NotStarted(now);
        LastSnapshotTimestampMs = 0;
        BusyProfile = new TimerProfile(0, "BUSY", "00000000-0000-4000-8000-000000000001", "INTERVAL", 0,
            new IntervalSettings(20 * TimerRules.Minute, 5 * TimerRules.Minute, 3, false), BarSettings.Default("busy"), now);
        CustomProfile = new TimerProfile(1, "CUSTOM", "00000000-0000-4000-8000-000000000002", "SIMPLE", 20 * TimerRules.Minute,
            null, BarSettings.Default("custom"), now);
        _nextPowerDriftMs = now + 60_000;
        SeedStorage();
        SeedApps();
        SetWifiConnected(Networks[0]);
        Scenarios.Apply(this, options);
    }

    public void Notify(StateKind kind) => Changed?.Invoke(kind);
    public void RaiseSequential(BSBState.StateUpdate update) => Sequential?.Invoke(update);

    public void SetWifiConnected(FakeNetwork n, string method = "dhcp", string? address = null, string? mask = null, string? gateway = null)
    {
        Wifi.State = "connected";
        Wifi.Ssid = n.Ssid;
        Wifi.Bssid = n.Bssid;
        Wifi.Channel = n.Channel;
        Wifi.Rssi = n.Rssi;
        Wifi.Security = n.Security;
        Wifi.IpMethod = method;
        Wifi.Address = address ?? "192.168.77.50";
        Wifi.Mask = mask ?? "255.255.255.0";
        Wifi.Gateway = gateway ?? "192.168.77.1";
    }

    public void SetWifiDisconnected()
    {
        Wifi.State = "disconnected";
        Wifi.Ssid = Wifi.Bssid = Wifi.Address = Wifi.Gateway = "";
        Wifi.Channel = Wifi.Rssi = 0;
    }

    public string AccountStatus => Wifi.State == "connected" ? "connected" : "disconnected";

    public string UptimeText()
    {
        var u = Uptime;
        return $"{u.Days:00}d {(long)u.TotalHours:00}h {u.Minutes:00}m {u.Seconds:00}s";
    }

    public enum SnapshotResult { Applied, Ignored, TooFarAhead }

    public SnapshotResult ApplySnapshot(TimerSnapshot snap)
    {
        long now = NowMs;
        if (snap.TimestampMs > now + TimerRules.MaxFutureMs) return SnapshotResult.TooFarAhead;
        if (snap.TimestampMs <= LastSnapshotTimestampMs) return SnapshotResult.Ignored;
        SetTimer(snap);
        return SnapshotResult.Applied;
    }

    void SetTimer(TimerSnapshot snap)
    {
        Timer = snap;
        LastSnapshotTimestampMs = Math.Max(LastSnapshotTimestampMs, snap.TimestampMs);
        if (snap.Bar.TriggerSmartHome || !snap.IsActive) SmartSwitchState = snap.IsActive && snap.Bar.TriggerSmartHome;
        Notify(StateKind.Timer);
    }

    public void InitTimer(TimerSnapshot snap) => SetTimer(snap);

    public bool ApplyProfile(string slot, TimerProfile p)
    {
        var current = slot == "busy" ? BusyProfile : CustomProfile;
        if (p.TimestampMs <= current.TimestampMs) return false;
        long now = NowMs;
        if (p.TimestampMs > now) p = p with { TimestampMs = now };
        if (slot == "busy") BusyProfile = p; else CustomProfile = p;
        Notify(StateKind.TimerProfiles);
        return true;
    }

    public void StartProfile(string slot)
    {
        var p = slot == "custom" ? CustomProfile : BusyProfile;
        SetTimer(p.ToStartSnapshot(Math.Max(NowMs, LastSnapshotTimestampMs + 1)));
    }

    public void TogglePause()
    {
        var t = Timer;
        if (!t.IsActive) return;
        long now = Math.Max(NowMs, LastSnapshotTimestampMs + 1);
        long left = t.RemainingMs(now) ?? 0;
        SetTimer(t.Type switch
        {
            "SIMPLE" => t with { IsPaused = !t.IsPaused, TimeLeftMs = left, TimestampMs = now },
            "INTERVAL" => t with { IsPaused = !t.IsPaused, IntervalLeftMs = left, TimestampMs = now },
            _ => t with { IsPaused = !t.IsPaused, TimestampMs = now },
        });
    }

    public void StopTimer()
    {
        if (!Timer.IsActive) return;
        SetTimer(TimerSnapshot.NotStarted(Math.Max(NowMs, LastSnapshotTimestampMs + 1), Timer.Bar));
    }

    public static readonly string[] InputKeys = ["up", "down", "ok", "back", "start", "busy", "custom", "off", "apps", "settings"];

    public void Input(string key)
    {
        long now = NowMs;
        InputLog.Add(new InputLogEntry(now, key));
        if (InputLog.Count > 1000) InputLog.RemoveRange(0, InputLog.Count - 1000);
        switch (key)
        {
            case "ok" or "back" or "start":
                var button = key switch { "ok" => BSBInput.Button.Ok, "back" => BSBInput.Button.Back, _ => BSBInput.Button.Start };
                foreach (var action in new[] { BSBInput.ButtonAction.Press, BSBInput.ButtonAction.Release })
                    RaiseSequential(new BSBState.StateUpdate { Input = new BSBInput.InputEvent { ButtonEvent = new BSBInput.ButtonEvent { Button = button, Action = action } } });
                if (key == "start")
                {
                    if (Timer.IsActive) TogglePause();
                    else if (Mode is "busy" or "custom") StartProfile(Mode);
                }
                break;
            case "up" or "down":
                RaiseSequential(new BSBState.StateUpdate { Input = new BSBInput.InputEvent { EncoderEvent = new BSBInput.EncoderEvent { Delta = key == "up" ? 1 : -1 } } });
                break;
            default:
                var pos = key switch
                {
                    "busy" => BSBInput.SwitchPosition.Busy,
                    "custom" => BSBInput.SwitchPosition.Custom,
                    "off" => BSBInput.SwitchPosition.Off,
                    "apps" => BSBInput.SwitchPosition.Apps,
                    _ => BSBInput.SwitchPosition.Settings,
                };
                RaiseSequential(new BSBState.StateUpdate { Input = new BSBInput.InputEvent { SwitchEvent = new BSBInput.SwitchEvent { Position = pos } } });
                Mode = key;
                if (key is "busy" or "custom") StartProfile(key);
                else StopTimer();
                break;
        }
    }

    public ApiToken MintToken(string name)
    {
        string token;
        do
        {
            token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        } while (Tokens.Any(t => t.ShortId == token[..8]));
        var t = new ApiToken { Token = token, Name = name, CreatedAt = NowMs, LastUsedAt = 0 };
        Tokens.Add(t);
        return t;
    }

    public QueueItem EnqueueApp(string appId, string type, string? version)
    {
        var item = new QueueItem { ItemId = _nextQueueId++, AppId = appId, Type = type, Version = version };
        Queue.Add(item);
        return item;
    }

    public void BeginReboot(string? newFirmwareVersion = null)
    {
        _pendingFirmwareVersion = newFirmwareVersion;
        _rebootUntilTicks = Environment.TickCount64 + (long)Options.RebootDuration.TotalMilliseconds;
        Draw.Clear();
        RunningAppId = null;
        AudioPlaying = null;
        Rebooting?.Invoke();
    }

    void FinishReboot()
    {
        _rebootUntilTicks = 0;
        BootTimeS = NowMs / 1000;
        if (BootTimeS <= 0) BootTimeS = 1;
        _uptime.Restart();
        RebootCount++;
        if (_pendingFirmwareVersion != null) FirmwareVersion = _pendingFirmwareVersion;
        _pendingFirmwareVersion = null;
        Update.OnRebooted();
    }

    bool _wasRebooting;

    public void Tick()
    {
        long now = NowMs;
        if (_wasRebooting && !IsRebooting) FinishReboot();
        _wasRebooting = IsRebooting;

        var advanced = TimerRules.Advance(Timer, now);
        if (advanced != null) SetTimer(advanced);

        Draw.Expire(now);

        if (AudioPlaying != null && now >= AudioUntilMs) AudioPlaying = null;

        if (MatterWindowUntilMs is long until && now > until)
        {
            MatterWindowUntilMs = null;
            if (MatterStatus == "started")
            {
                MatterStatus = "failed";
                MatterStatusTimestampS = now / 1000;
                Notify(StateKind.Matter);
            }
        }

        if (now >= _nextPowerDriftMs)
        {
            _nextPowerDriftMs = now + 60_000;
            DriftPower();
        }

        Update.Tick(now);
        TickQueue(now);
    }

    void DriftPower()
    {
        bool changed = false;
        if (Power.State == "charging")
        {
            Power.Charge = Math.Min(100, Power.Charge + 1);
            if (Power.Charge == 100) { Power.State = "charged"; Power.CurrentMa = 0; }
            changed = true;
        }
        else if (Power.State == "discharging" && Power.Charge > 1)
        {
            Power.Charge--;
            changed = true;
        }
        if (changed)
        {
            Power.VoltageMv = 3300 + Power.Charge * 9;
            Notify(StateKind.Power);
        }
    }

    void TickQueue(long now)
    {
        var item = Queue.FirstOrDefault();
        if (item == null) return;
        if (item.Status == "pending")
        {
            item.Status = "in_progress";
            item.StartedAtMs = now;
            item.Step = item.Type == "install" ? "download" : "remove";
            item.Progress = 0;
            EmitQueueDetail(item);
            return;
        }
        long elapsed = now - item.StartedAtMs;
        if (item.Type == "install")
        {
            if (Wifi.State != "connected")
            {
                FinishQueueItem(item, BSBState.Apps.QueueError.Download);
                return;
            }
            string step = elapsed < 1500 ? "download" : elapsed < 2200 ? "unpack" : elapsed < 2800 ? "install" : "done";
            int progress = (int)Math.Min(100, elapsed * 100 / 2800);
            if (step == "done")
            {
                var existing = Apps.FirstOrDefault(a => a.Id == item.AppId);
                if (existing != null && RunningAppId == item.AppId)
                {
                    FinishQueueItem(item, BSBState.Apps.QueueError.AppRunning);
                    return;
                }
                if (existing != null) Apps.Remove(existing);
                string name = item.AppId.Split('.').Last();
                Apps.Add(new AppEntry { Id = item.AppId, Name = name, Version = item.Version ?? "1.0.0", ApiVersion = ApiVersion, Description = "Installed from URL by the simulator" });
                Storage.WriteText($"/ext/user_assets/{item.AppId}/appmeta/manifest.json",
                    new JsonObject { ["format_version"] = 1, ["id"] = item.AppId, ["name"] = name, ["version"] = item.Version ?? "1.0.0", ["api_version"] = ApiVersion }.ToJsonString());
                FinishQueueItem(item, BSBState.Apps.QueueError.None);
                return;
            }
            if (step != item.Step || progress - (item.Progress ?? 0) >= 10)
            {
                item.Step = step;
                item.Progress = progress;
                EmitQueueDetail(item);
            }
        }
        else if (elapsed >= 500)
        {
            var app = Apps.FirstOrDefault(a => a.Id == item.AppId);
            if (app == null) FinishQueueItem(item, BSBState.Apps.QueueError.NotFound);
            else if (RunningAppId == app.Id) FinishQueueItem(item, BSBState.Apps.QueueError.AppRunning);
            else
            {
                Apps.Remove(app);
                Storage.Remove($"/ext/user_assets/{app.Id}");
                FinishQueueItem(item, BSBState.Apps.QueueError.None);
            }
        }
    }

    void EmitQueueDetail(QueueItem _) => Notify(StateKind.AppsState);

    public void FinishQueueItem(QueueItem item, BSBState.Apps.QueueError error)
    {
        Queue.Remove(item);
        RaiseSequential(new BSBState.StateUpdate
        {
            AppsEvent = new BSBState.Apps.Event { QueueOperationResult = new BSBState.Apps.QueueOperationResult { ItemId = item.ItemId, Error = error } },
        });
    }

    void SeedStorage()
    {
        var s = Storage;
        s.MkDir("/ext/user_assets/draw_tool", true);
        s.MkDir("/ext/apps_data/js_apps", true);
        s.MkDir("/ext/update", true);
        string[] anims = ["back_soon_72x16", "booked_72x16", "chill_time_72x16", "coding_72x16", "dnd_72x16", "flow_72x16",
            "keep_out_72x16", "low_social_battery_72x16", "lunch_72x16", "meeting_72x16", "on_air_72x16", "on_call_72x16",
            "wave_invitation_72x16", "transition_select_72x16", "start_menu_31x16", "spinner_back_16x16", "spinner_front_8x8"];
        foreach (var a in anims) s.Write($"/ext/apps_assets/shared/animations/{a}.anim", "SIMANIM0"u8, false);
        foreach (var snd in new[] { "volume_change", "calendar_event_starts", "calendar_reminder_ends" })
            s.Write($"/ext/apps_assets/shared/sounds/{snd}.snd", new byte[8820], false);
        s.Write("/ext/apps_assets/shared/images/unknown_app_front_8x8.image", new byte[64], false);
        string[] themes = ["busy", "back_soon", "booked", "chill_time", "coding", "dnd", "flow", "keep_out", "low_social_battery", "lunch", "meeting", "on_air", "on_call"];
        for (int i = 0; i < themes.Length; i++)
            s.WriteText($"/ext/apps_assets/busy/themes/{themes[i]}/theme.json", $"{{\"bg_path\":\"{themes[i]}_72x16.anim\",\"order\":{i}}}");
        s.WriteText("/ext/log.txt", "[sim] BUSY Bar simulator log\n");
    }

    void SeedApps()
    {
        var clock = new AppEntry
        {
            Id = "sim.example.clock",
            Name = "Sim Clock",
            Version = "1.0.0",
            ApiVersion = "20.0.0",
            Description = "Fake clock app provided by the simulator",
            SettingsVersion = 1,
            SettingsDefaults = new JsonObject { ["show_seconds"] = true, ["color"] = "#FF8800" },
        };
        clock.SettingsValues = (JsonObject)clock.SettingsDefaults.DeepClone();
        var counter = new AppEntry
        {
            Id = "sim.example.counter",
            Name = "Sim Counter",
            Version = "0.2.1",
            ApiVersion = "27.0.0",
            Description = "Fake counter app without settings",
            IsDebug = true,
        };
        Apps.Add(clock);
        Apps.Add(counter);
        foreach (var a in Apps)
        {
            var manifest = new JsonObject { ["format_version"] = 1, ["id"] = a.Id, ["name"] = a.Name, ["version"] = a.Version, ["api_version"] = a.ApiVersion, ["description"] = a.Description, ["author"] = a.Author };
            Storage.WriteText($"/ext/user_assets/{a.Id}/appmeta/manifest.json", manifest.ToJsonString());
            Storage.WriteText($"/ext/user_assets/{a.Id}/scripts/main.js", "// simulator placeholder\n");
        }
        Storage.WriteText("/ext/user_assets/sim.example.clock/appmeta/settings.json",
            """{"version":1,"fields":[{"id":"show_seconds","type":"boolean","title":"Show seconds","default":true},{"id":"color","type":"color","title":"Colour","default":"#FF8800"}]}""");
    }
}
