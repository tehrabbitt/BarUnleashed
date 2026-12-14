// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Link.Screen;

namespace BarUnleashed.Link.Stream;

public enum BatteryState { Discharging = 0, Charging = 1, Charged = 2 }

public enum WifiLinkState { Unknown, Inactive, Connected, Connecting, Disconnecting, Reconnecting }

public enum WifiSecurity { Unknown = 0, Open, Wpa, Wpa2, Wep, WpaWpa2, Wpa3, Wpa2Wpa3 }

public enum IpProtocol { IPv4 = 0, IPv6 = 1 }

public enum IpMethod { Dhcp = 0, Static = 1 }

public enum FirmwareUpdateEvent { SessionStart = 0, SessionStop, ActionBegin, ActionDone, DetailChange, ActionProgress, None }

public enum FirmwareUpdateAction { Download = 0, ShaVerification, Unpack, InstallationPrepare, InstallationApply, None }

public enum FirmwareUpdateStatus
{
    Ok = 0, BatteryLow, Busy, DownloadFailure, DownloadAbort, ShaMismatch,
    UnpackCreateStagingDirectoryFailure, UnpackArchiveOpenFailure, UnpackArchiveUnpackFailure,
    InstallationPrepareManifestNotFound, InstallationPrepareManifestInvalid,
    InstallationPrepareSessionConfigSetupFailure, InstallationPreparePointerSetupFailure, UnknownFailure,
}

public enum FirmwareCheckEvent { Start = 0, Stop = 1, None = 2 }

public enum FirmwareCheckResult { Unknown, Available, NotAvailable, Failure, Idle }

public enum MatterCommissioning { NeverStarted = 0, Started, CompletedSuccessfully, Failed }

public enum BleStatus { Reset = 0, Initialization, Ready, Advertising, Connectable, Connected, Error }

public enum AppQueueError
{
    None = 0, Download, Unpack, Manifest, ApiVersion, Storage, Timeout, NotFound, QueueFull, Cancelled, AppRunning, Parameter, Internal,
}

public enum InputButton { Ok = 0, Back = 1, Start = 2 }

public enum ButtonAction { Press = 0, Release = 1 }

public enum SwitchPosition { Busy = 0, Custom = 1, Off = 2, Apps = 3, Settings = 4 }

public enum DeviceErrorCause { ResourceLimit = 0 }

public enum DeviceErrorSeverity { Fatal = 0, Error = 1, Warning = 2 }

public sealed record PowerInfo(BatteryState Status, int ChargePercent, int BatteryVoltageMv, int BatteryCurrentMa, int UsbVoltageMv);

public sealed record BrightnessInfo(bool IsAutomatic, int? ManualLevel, int ActualLevel);

public sealed record WifiIpAddress(IpProtocol Protocol, IpMethod Method, string Address, string Gateway, string Netmask);

public sealed record WifiInfo(
    WifiLinkState State,
    string? Ssid,
    string? Bssid,
    int Channel,
    int Rssi,
    WifiSecurity Security,
    IReadOnlyList<WifiIpAddress> Addresses);

public sealed record FirmwareUpdateInfo(FirmwareUpdateEvent Event, FirmwareUpdateAction Action, FirmwareUpdateStatus Status);

public sealed record FirmwareCheckInfo(FirmwareCheckEvent Event, FirmwareCheckResult Result, string? AvailableVersion);

/// <summary>Window in minutes since local midnight on the bar.</summary>
public sealed record AutoUpdateInfo(bool Enabled, int WindowStartMinutes, int WindowEndMinutes);

public sealed record TimezoneInfo(string Name, int OffsetMinutes, string Abbreviation);

public sealed record MatterInfo(int FabricCount, MatterCommissioning Commissioning, DateTimeOffset? CommissioningTime);

public sealed record BleInfo(BleStatus Status, string? RemoteAddress);

public sealed record TimerProfileJson(string Slot, string Json);

public sealed record AppQueueDetail(uint ItemId, string Step, int? Progress);

public sealed record AppQueueResult(uint ItemId, AppQueueError Error);

public sealed record DeviceError(DeviceErrorCause Cause, DeviceErrorSeverity Severity)
{
    public bool IsClientLimit => Cause == DeviceErrorCause.ResourceLimit;
}

public abstract record DeviceInput;

public sealed record ButtonInput(InputButton Button, ButtonAction Action) : DeviceInput;

public sealed record SwitchInput(SwitchPosition Position) : DeviceInput;

public sealed record EncoderInput(int Delta) : DeviceInput;

public sealed record ScreenFrame(DisplayKind Display, ScreenImage Image, FrameEncoding Encoding, DateTimeOffset DeviceTime);

/// <summary>One typed update decoded from the stream. DeviceTime is the bar clock of the carrying message.</summary>
public abstract record StateChange
{
    public DateTimeOffset DeviceTime { get; init; }
}

public sealed record NameChanged(string Name) : StateChange;

/// <summary>Power is null when the bar reports its power state as unknown.</summary>
public sealed record PowerChanged(PowerInfo? Power) : StateChange;

public sealed record BrightnessChanged(BrightnessInfo Brightness) : StateChange;

public sealed record VolumeChanged(int Volume) : StateChange;

public sealed record WifiChanged(WifiInfo Wifi) : StateChange;

public sealed record FirmwareUpdateChanged(FirmwareUpdateInfo Update) : StateChange;

public sealed record FirmwareCheckChanged(FirmwareCheckInfo Check) : StateChange;

public sealed record AutoUpdateChanged(AutoUpdateInfo AutoUpdate) : StateChange;

public sealed record TimezoneChanged(TimezoneInfo Timezone) : StateChange;

public sealed record MatterChanged(MatterInfo Matter) : StateChange;

/// <summary>Json is the BusySnapshot document text, as returned by GET /api/busy/snapshot.</summary>
public sealed record TimerChanged(string Json) : StateChange;

/// <summary>One entry per slot ("busy", "custom"), each with its BusyProfile JSON text.</summary>
public sealed record TimerProfilesChanged(IReadOnlyList<TimerProfileJson> Profiles) : StateChange;

public sealed record BleChanged(BleInfo Ble) : StateChange;

public sealed record AppQueueProgressChanged(AppQueueDetail Detail) : StateChange;

public sealed record AppQueueCompleted(AppQueueResult Result) : StateChange;

public sealed record InputReceived(DeviceInput Input) : StateChange;

public sealed record FrameReceived(ScreenFrame Frame) : StateChange;

public sealed record DecodedStateMessage(DateTimeOffset DeviceTime, IReadOnlyList<StateChange> Changes, DeviceError? Error)
{
    /// <summary>Updates that were present but could not be decoded (for example a corrupt frame).</summary>
    public int SkippedUpdates { get; init; }

    public bool IsHeartbeat => Changes.Count == 0 && Error is null && SkippedUpdates == 0;
}

/// <summary>Latest known value of every state kind. Null means not yet received.</summary>
public sealed record DeviceLiveState
{
    public static DeviceLiveState Empty { get; } = new();

    public DateTimeOffset? DeviceTime { get; init; }
    public string? Name { get; init; }
    public bool PowerKnown { get; init; }
    public PowerInfo? Power { get; init; }
    public BrightnessInfo? Brightness { get; init; }
    public int? Volume { get; init; }
    public WifiInfo? Wifi { get; init; }
    public FirmwareUpdateInfo? FirmwareUpdate { get; init; }
    public FirmwareCheckInfo? FirmwareCheck { get; init; }
    public AutoUpdateInfo? AutoUpdate { get; init; }
    public TimezoneInfo? Timezone { get; init; }
    public MatterInfo? Matter { get; init; }
    public string? TimerJson { get; init; }
    public IReadOnlyList<TimerProfileJson>? TimerProfiles { get; init; }
    public BleInfo? Ble { get; init; }
    public AppQueueDetail? AppQueue { get; init; }
    public ScreenFrame? FrontFrame { get; init; }

    public DeviceLiveState Apply(StateChange change)
    {
        var s = change switch
        {
            NameChanged c => this with { Name = c.Name },
            PowerChanged c => this with { PowerKnown = c.Power is not null, Power = c.Power },
            BrightnessChanged c => this with { Brightness = c.Brightness },
            VolumeChanged c => this with { Volume = c.Volume },
            WifiChanged c => this with { Wifi = c.Wifi },
            FirmwareUpdateChanged c => this with { FirmwareUpdate = c.Update },
            FirmwareCheckChanged c => this with { FirmwareCheck = c.Check },
            AutoUpdateChanged c => this with { AutoUpdate = c.AutoUpdate },
            TimezoneChanged c => this with { Timezone = c.Timezone },
            MatterChanged c => this with { Matter = c.Matter },
            TimerChanged c => this with { TimerJson = c.Json },
            TimerProfilesChanged c => this with { TimerProfiles = MergeProfiles(TimerProfiles, c.Profiles) },
            BleChanged c => this with { Ble = c.Ble },
            AppQueueProgressChanged c => this with { AppQueue = c.Detail },
            FrameReceived c when c.Frame.Display == DisplayKind.Front => this with { FrontFrame = c.Frame },
            _ => this,
        };
        return s.DeviceTime is null || change.DeviceTime > s.DeviceTime ? s with { DeviceTime = change.DeviceTime } : s;
    }

    private static IReadOnlyList<TimerProfileJson> MergeProfiles(IReadOnlyList<TimerProfileJson>? old, IReadOnlyList<TimerProfileJson> incoming)
    {
        if (old is null) return incoming;
        var merged = old.ToDictionary(p => p.Slot, StringComparer.OrdinalIgnoreCase);
        foreach (var p in incoming) merged[p.Slot] = p;
        return merged.Values.ToArray();
    }
}
