// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;

namespace BarUnleashed.Simulator;

/// <summary>Simulated firmware update service: check, self install with download progress, pushed bundles.</summary>
public sealed class UpdateEngine(DeviceState s)
{
    public const int MinBatteryPercent = 40;

    enum Phase { Idle, Download, Sha, Unpack, Prepare, Apply }

    Phase _phase = Phase.Idle;
    long _phaseStartMs;
    long _checkDoneAtMs;
    string? _targetVersion;

    public string Event { get; private set; } = "none";
    public string Action { get; private set; } = "none";
    public string Status { get; private set; } = "ok";
    public string Detail { get; private set; } = "";
    public long SpeedBytesPerSec { get; private set; }
    public long ReceivedBytes { get; private set; }
    public long TotalBytes { get; private set; }

    public string? ServerVersion { get; set; }
    public string AvailableVersion { get; private set; } = "";
    public string CheckEvent { get; private set; } = "none";
    public string CheckStatus { get; private set; } = "none";

    public bool AutoEnabled { get; set; } = true;
    public string IntervalStart { get; set; } = "02:00";
    public string IntervalEnd { get; set; } = "05:00";

    public bool IsAllowed => s.Power.Charge >= MinBatteryPercent;
    public bool IsInstalling => _phase != Phase.Idle;
    public bool IsChecking => CheckEvent == "start";

    public int ProgressPercent => _phase switch
    {
        Phase.Download => TotalBytes > 0 ? (int)(ReceivedBytes * 70 / TotalBytes) : 0,
        Phase.Sha => 75,
        Phase.Unpack => 85,
        Phase.Prepare => 92,
        Phase.Apply => 99,
        _ => 0,
    };

    long Scaled(long ms) => (long)(ms / s.Options.UpdateSpeedFactor);

    public void SetAvailable(string version)
    {
        ServerVersion = version;
        AvailableVersion = version;
        CheckEvent = "stop";
        CheckStatus = "available";
    }

    public string? StartCheck()
    {
        if (IsInstalling || IsChecking) return "busy";
        CheckEvent = "start";
        CheckStatus = "none";
        _checkDoneAtMs = s.NowMs + Scaled(1000);
        s.Notify(StateKind.UpdateCheck);
        return null;
    }

    public void StartSelfInstall(string version)
    {
        _targetVersion = version;
        TotalBytes = 1_800_000;
        ReceivedBytes = 0;
        SpeedBytesPerSec = 0;
        Enter(Phase.Download, "download");
        Event = "session_start";
        s.Notify(StateKind.UpdateState);
    }

    public void StartPushedInstall(string? version)
    {
        _targetVersion = version;
        TotalBytes = ReceivedBytes = SpeedBytesPerSec = 0;
        Event = "session_start";
        Enter(Phase.Unpack, "unpack");
    }

    public void AbortDownload()
    {
        if (_phase != Phase.Download) return;
        _phase = Phase.Idle;
        Status = "download_abort";
        Event = "session_stop";
        Action = "none";
        Detail = "Download aborted";
        SpeedBytesPerSec = 0;
        s.Notify(StateKind.UpdateState);
    }

    void Enter(Phase p, string action)
    {
        _phase = p;
        _phaseStartMs = s.NowMs;
        Action = action;
        Event = "action_begin";
        Status = "ok";
        Detail = "";
        s.Notify(StateKind.UpdateState);
    }

    public void Tick(long now)
    {
        if (IsChecking && now >= _checkDoneAtMs)
        {
            CheckEvent = "stop";
            if (s.Wifi.State != "connected")
            {
                CheckStatus = "failure";
                AvailableVersion = "";
            }
            else if (ServerVersion != null && SemVer.TryParse(ServerVersion, out var sv) && SemVer.TryParse(s.FirmwareVersion, out var cur) && sv > cur)
            {
                CheckStatus = "available";
                AvailableVersion = ServerVersion;
            }
            else
            {
                CheckStatus = "not_available";
                AvailableVersion = "";
            }
            s.Notify(StateKind.UpdateCheck);
        }

        long elapsed = now - _phaseStartMs;
        switch (_phase)
        {
            case Phase.Download:
                if (s.Wifi.State != "connected")
                {
                    Fail("download_failure", "Wi-Fi disconnected");
                    return;
                }
                long duration = Scaled(5000);
                long received = Math.Min(TotalBytes, TotalBytes * elapsed / Math.Max(1, duration));
                if (received - ReceivedBytes >= TotalBytes / 20 || received == TotalBytes)
                {
                    SpeedBytesPerSec = TotalBytes * 1000 / Math.Max(1, duration);
                    ReceivedBytes = received;
                    Event = "action_progress";
                    s.Notify(StateKind.UpdateState);
                }
                if (received >= TotalBytes)
                {
                    SpeedBytesPerSec = 0;
                    Done();
                    Enter(Phase.Sha, "sha_verification");
                }
                break;
            case Phase.Sha when elapsed >= Scaled(700):
                Done();
                Enter(Phase.Unpack, "unpack");
                break;
            case Phase.Unpack when elapsed >= Scaled(1000):
                Done();
                Enter(Phase.Prepare, "prepare");
                break;
            case Phase.Prepare when elapsed >= Scaled(700):
                Done();
                Enter(Phase.Apply, "apply");
                break;
            case Phase.Apply when elapsed >= Scaled(500):
                _phase = Phase.Idle;
                Event = "session_stop";
                s.Notify(StateKind.UpdateState);
                s.BeginReboot(_targetVersion);
                break;
        }
    }

    void Done()
    {
        Event = "action_done";
        Status = "ok";
        s.Notify(StateKind.UpdateState);
    }

    void Fail(string status, string detail)
    {
        _phase = Phase.Idle;
        Event = "session_stop";
        Status = status;
        Detail = detail;
        Action = "none";
        s.Notify(StateKind.UpdateState);
    }

    public void OnRebooted()
    {
        Event = "none";
        Action = "none";
        Status = "ok";
        Detail = "";
        ReceivedBytes = TotalBytes = SpeedBytesPerSec = 0;
        if (AvailableVersion.Length > 0 && AvailableVersion == s.FirmwareVersion)
        {
            AvailableVersion = "";
            CheckStatus = "none";
            CheckEvent = "none";
        }
    }

    public JsonObject ToJson() => new()
    {
        ["install"] = new JsonObject
        {
            ["is_allowed"] = IsAllowed,
            ["event"] = Event,
            ["action"] = Action,
            ["status"] = Status,
            ["detail"] = Detail,
            ["download"] = new JsonObject
            {
                ["speed_bytes_per_sec"] = SpeedBytesPerSec,
                ["received_bytes"] = ReceivedBytes,
                ["total_bytes"] = TotalBytes,
            },
        },
        ["check"] = new JsonObject
        {
            ["available_version"] = AvailableVersion,
            ["event"] = CheckEvent,
            ["status"] = CheckStatus,
        },
    };

    public static int ParseHhMm(string s) => int.Parse(s[..2]) * 60 + int.Parse(s[3..]);
}
