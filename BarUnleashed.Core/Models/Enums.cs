// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using BarUnleashed.Core.Json;

namespace BarUnleashed.Core.Models;

// Every enum has Unknown = 0 so that values added by newer firmware do not break parsing.

[JsonConverter(typeof(TransportTypeConverter))]
public enum TransportType { Unknown, Usb, Wifi }
public sealed class TransportTypeConverter() : TolerantEnumConverter<TransportType>(
    (TransportType.Usb, "usb"), (TransportType.Wifi, "wifi"));

[JsonConverter(typeof(AccessModeConverter))]
public enum AccessMode { Unknown, Disabled, Enabled, Key }
public sealed class AccessModeConverter() : TolerantEnumConverter<AccessMode>(
    (AccessMode.Disabled, "disabled"), (AccessMode.Enabled, "enabled"), (AccessMode.Key, "key"));

[JsonConverter(typeof(FirmwareSecurityConverter))]
public enum FirmwareSecurity { Unknown, Secure, Insecure, Other }
public sealed class FirmwareSecurityConverter() : TolerantEnumConverter<FirmwareSecurity>(
    (FirmwareSecurity.Unknown, "unknown"), (FirmwareSecurity.Secure, "secure"),
    (FirmwareSecurity.Insecure, "insecure"), (FirmwareSecurity.Other, "other"));

[JsonConverter(typeof(PowerStateConverter))]
public enum PowerState { Unknown, Discharging, Charging, Charged }
public sealed class PowerStateConverter() : TolerantEnumConverter<PowerState>(
    (PowerState.Discharging, "discharging"), (PowerState.Charging, "charging"), (PowerState.Charged, "charged"));

[JsonConverter(typeof(TimerTypeConverter))]
public enum TimerType { Unknown, NotStarted, Infinite, Simple, Interval }
public sealed class TimerTypeConverter() : TolerantEnumConverter<TimerType>(
    (TimerType.NotStarted, "NOT_STARTED"), (TimerType.Infinite, "INFINITE"),
    (TimerType.Simple, "SIMPLE"), (TimerType.Interval, "INTERVAL"));

[JsonConverter(typeof(ProfileSlotConverter))]
public enum ProfileSlot { Unknown, Busy, Custom }
public sealed class ProfileSlotConverter() : TolerantEnumConverter<ProfileSlot>(
    (ProfileSlot.Busy, "busy"), (ProfileSlot.Custom, "custom"));

[JsonConverter(typeof(WifiStateConverter))]
public enum WifiState { Unknown, Disconnected, Connected, Connecting, Disconnecting, Reconnecting }
public sealed class WifiStateConverter() : TolerantEnumConverter<WifiState>(
    (WifiState.Unknown, "unknown"), (WifiState.Disconnected, "disconnected"), (WifiState.Connected, "connected"),
    (WifiState.Connecting, "connecting"), (WifiState.Disconnecting, "disconnecting"), (WifiState.Reconnecting, "reconnecting"));

[JsonConverter(typeof(WifiSecurityConverter))]
public enum WifiSecurity { Unknown, Open, Wpa, Wpa2, Wep, WpaWpa2, Wpa3, Wpa2Wpa3, Unsupported }
public sealed class WifiSecurityConverter() : TolerantEnumConverter<WifiSecurity>(
    (WifiSecurity.Open, "Open"), (WifiSecurity.Wpa, "WPA"), (WifiSecurity.Wpa2, "WPA2"), (WifiSecurity.Wep, "WEP"),
    (WifiSecurity.WpaWpa2, "WPA/WPA2"), (WifiSecurity.Wpa3, "WPA3"), (WifiSecurity.Wpa2Wpa3, "WPA2/WPA3"),
    (WifiSecurity.Unsupported, "Unsupported"));

[JsonConverter(typeof(IpMethodConverter))]
public enum IpMethod { Unknown, Dhcp, Static }
public sealed class IpMethodConverter() : TolerantEnumConverter<IpMethod>(
    (IpMethod.Dhcp, "dhcp"), (IpMethod.Static, "static"));

[JsonConverter(typeof(IpTypeConverter))]
public enum IpType { Unknown, Ipv4, Ipv6 }
public sealed class IpTypeConverter() : TolerantEnumConverter<IpType>(
    (IpType.Ipv4, "ipv4"), (IpType.Ipv6, "ipv6"));

[JsonConverter(typeof(BleStateConverter))]
public enum BleState { Unknown, Reset, Initialization, Disabled, Enabled, Connectable, Connected, Error }
public sealed class BleStateConverter() : TolerantEnumConverter<BleState>(
    (BleState.Reset, "reset"), (BleState.Initialization, "initialization"), (BleState.Disabled, "disabled"),
    (BleState.Enabled, "enabled"), (BleState.Connectable, "connectable"), (BleState.Connected, "connected"),
    (BleState.Error, "internal error"));

[JsonConverter(typeof(SmartHomePairingStateConverter))]
public enum SmartHomePairingState { Unknown, NeverStarted, Started, CompletedSuccessfully, Failed }
public sealed class SmartHomePairingStateConverter() : TolerantEnumConverter<SmartHomePairingState>(
    (SmartHomePairingState.NeverStarted, "never_started"), (SmartHomePairingState.Started, "started"),
    (SmartHomePairingState.CompletedSuccessfully, "completed_successfully"), (SmartHomePairingState.Failed, "failed"));

[JsonConverter(typeof(SwitchStartupConverter))]
public enum SwitchStartup { Unknown, Off, On, Toggle, Last }
public sealed class SwitchStartupConverter() : TolerantEnumConverter<SwitchStartup>(
    (SwitchStartup.Off, "off"), (SwitchStartup.On, "on"), (SwitchStartup.Toggle, "toggle"), (SwitchStartup.Last, "last"));

[JsonConverter(typeof(StorageEntryTypeConverter))]
public enum StorageEntryType { Unknown, File, Directory }
public sealed class StorageEntryTypeConverter() : TolerantEnumConverter<StorageEntryType>(
    (StorageEntryType.File, "file"), (StorageEntryType.Directory, "dir"));

[JsonConverter(typeof(UpdateEventConverter))]
public enum UpdateEvent { Unknown, SessionStart, SessionStop, ActionBegin, ActionDone, DetailChange, ActionProgress, None }
public sealed class UpdateEventConverter() : TolerantEnumConverter<UpdateEvent>(
    (UpdateEvent.SessionStart, "session_start"), (UpdateEvent.SessionStop, "session_stop"),
    (UpdateEvent.ActionBegin, "action_begin"), (UpdateEvent.ActionDone, "action_done"),
    (UpdateEvent.DetailChange, "detail_change"), (UpdateEvent.ActionProgress, "action_progress"), (UpdateEvent.None, "none"));

[JsonConverter(typeof(UpdateActionConverter))]
public enum UpdateAction { Unknown, Download, ShaVerification, Unpack, Prepare, Apply, None }
public sealed class UpdateActionConverter() : TolerantEnumConverter<UpdateAction>(
    (UpdateAction.Download, "download"), (UpdateAction.ShaVerification, "sha_verification"), (UpdateAction.Unpack, "unpack"),
    (UpdateAction.Prepare, "prepare"), (UpdateAction.Apply, "apply"), (UpdateAction.None, "none"));

[JsonConverter(typeof(UpdateInstallStatusConverter))]
public enum UpdateInstallStatus
{
    Unknown, Ok, BatteryLow, Busy, DownloadFailure, DownloadAbort, ShaMismatch, UnpackStagingDirFailure,
    UnpackArchiveOpenFailure, UnpackArchiveUnpackFailure, InstallManifestNotFound, InstallManifestInvalid,
    InstallSessionConfigFailure, InstallPointerSetupFailure, UnknownFailure,
}
public sealed class UpdateInstallStatusConverter() : TolerantEnumConverter<UpdateInstallStatus>(
    (UpdateInstallStatus.Ok, "ok"), (UpdateInstallStatus.BatteryLow, "battery_low"), (UpdateInstallStatus.Busy, "busy"),
    (UpdateInstallStatus.DownloadFailure, "download_failure"), (UpdateInstallStatus.DownloadAbort, "download_abort"),
    (UpdateInstallStatus.ShaMismatch, "sha_mismatch"), (UpdateInstallStatus.UnpackStagingDirFailure, "unpack_staging_dir_failure"),
    (UpdateInstallStatus.UnpackArchiveOpenFailure, "unpack_archive_open_failure"),
    (UpdateInstallStatus.UnpackArchiveUnpackFailure, "unpack_archive_unpack_failure"),
    (UpdateInstallStatus.InstallManifestNotFound, "install_manifest_not_found"),
    (UpdateInstallStatus.InstallManifestInvalid, "install_manifest_invalid"),
    (UpdateInstallStatus.InstallSessionConfigFailure, "install_session_config_failure"),
    (UpdateInstallStatus.InstallPointerSetupFailure, "install_pointer_setup_failure"),
    (UpdateInstallStatus.UnknownFailure, "unknown_failure"));

[JsonConverter(typeof(UpdateCheckEventConverter))]
public enum UpdateCheckEvent { Unknown, Start, Stop, None }
public sealed class UpdateCheckEventConverter() : TolerantEnumConverter<UpdateCheckEvent>(
    (UpdateCheckEvent.Start, "start"), (UpdateCheckEvent.Stop, "stop"), (UpdateCheckEvent.None, "none"));

[JsonConverter(typeof(UpdateCheckStatusConverter))]
public enum UpdateCheckStatus { Unknown, Available, NotAvailable, Failure, None }
public sealed class UpdateCheckStatusConverter() : TolerantEnumConverter<UpdateCheckStatus>(
    (UpdateCheckStatus.Available, "available"), (UpdateCheckStatus.NotAvailable, "not_available"),
    (UpdateCheckStatus.Failure, "failure"), (UpdateCheckStatus.None, "none"));

[JsonConverter(typeof(AccountConnectionStatusConverter))]
public enum AccountConnectionStatus { Unknown, Error, Disconnected, Connected }
public sealed class AccountConnectionStatusConverter() : TolerantEnumConverter<AccountConnectionStatus>(
    (AccountConnectionStatus.Error, "error"), (AccountConnectionStatus.Disconnected, "disconnected"),
    (AccountConnectionStatus.Connected, "connected"));

[JsonConverter(typeof(ClientCertTypeConverter))]
public enum ClientCertType { Unknown, Default, Custom, None }
public sealed class ClientCertTypeConverter() : TolerantEnumConverter<ClientCertType>(
    (ClientCertType.Default, "default"), (ClientCertType.Custom, "custom"), (ClientCertType.None, "none"));

[JsonConverter(typeof(AppQueueStatusConverter))]
public enum AppQueueStatus { Unknown, Pending, InProgress }
public sealed class AppQueueStatusConverter() : TolerantEnumConverter<AppQueueStatus>(
    (AppQueueStatus.Pending, "pending"), (AppQueueStatus.InProgress, "in_progress"));

[JsonConverter(typeof(AppQueueOperationTypeConverter))]
public enum AppQueueOperationType { Unknown, Install, Remove }
public sealed class AppQueueOperationTypeConverter() : TolerantEnumConverter<AppQueueOperationType>(
    (AppQueueOperationType.Install, "install"), (AppQueueOperationType.Remove, "remove"));

public enum InputKey { Unknown, Up, Down, Ok, Back, Start, Busy, Custom, Off, Apps, Settings }
public sealed class InputKeyConverter() : TolerantEnumConverter<InputKey>(
    (InputKey.Up, "up"), (InputKey.Down, "down"), (InputKey.Ok, "ok"), (InputKey.Back, "back"), (InputKey.Start, "start"),
    (InputKey.Busy, "busy"), (InputKey.Custom, "custom"), (InputKey.Off, "off"), (InputKey.Apps, "apps"),
    (InputKey.Settings, "settings"));

public enum DisplayId { Front = 0, Back = 1 }

[JsonConverter(typeof(DisplayTargetConverter))]
public enum DisplayTarget { Unknown, Front, Back }
public sealed class DisplayTargetConverter() : TolerantEnumConverter<DisplayTarget>(
    (DisplayTarget.Front, "front"), (DisplayTarget.Back, "back"));

[JsonConverter(typeof(DrawAlignConverter))]
public enum DrawAlign { Unknown, TopLeft, TopMid, TopRight, MidLeft, Center, MidRight, BottomLeft, BottomMid, BottomRight }
public sealed class DrawAlignConverter() : TolerantEnumConverter<DrawAlign>(
    (DrawAlign.TopLeft, "top_left"), (DrawAlign.TopMid, "top_mid"), (DrawAlign.TopRight, "top_right"),
    (DrawAlign.MidLeft, "mid_left"), (DrawAlign.Center, "center"), (DrawAlign.MidRight, "mid_right"),
    (DrawAlign.BottomLeft, "bottom_left"), (DrawAlign.BottomMid, "bottom_mid"), (DrawAlign.BottomRight, "bottom_right"));

[JsonConverter(typeof(DrawFontConverter))]
public enum DrawFont { Unknown, Tiny, Small, Normal, Condensed, Bold, Large, ExtraLarge, Global, Superscript }
public sealed class DrawFontConverter() : TolerantEnumConverter<DrawFont>(
    (DrawFont.Tiny, "tiny"), (DrawFont.Small, "small"), (DrawFont.Normal, "normal"), (DrawFont.Condensed, "condensed"),
    (DrawFont.Bold, "bold"), (DrawFont.Large, "large"), (DrawFont.ExtraLarge, "extra_large"), (DrawFont.Global, "global"),
    (DrawFont.Superscript, "superscript"));

[JsonConverter(typeof(RectangleFillConverter))]
public enum RectangleFill { Unknown, None, Solid, GradientHorizontal, GradientVertical }
public sealed class RectangleFillConverter() : TolerantEnumConverter<RectangleFill>(
    (RectangleFill.None, "none"), (RectangleFill.Solid, "solid"),
    (RectangleFill.GradientHorizontal, "gradient_h"), (RectangleFill.GradientVertical, "gradient_v"));

[JsonConverter(typeof(CountdownDirectionConverter))]
public enum CountdownDirection { Unknown, TimeLeft, TimeSince }
public sealed class CountdownDirectionConverter() : TolerantEnumConverter<CountdownDirection>(
    (CountdownDirection.TimeLeft, "time_left"), (CountdownDirection.TimeSince, "time_since"));

[JsonConverter(typeof(ShowHoursConverter))]
public enum ShowHours { Unknown, WhenNonZero, Always }
public sealed class ShowHoursConverter() : TolerantEnumConverter<ShowHours>(
    (ShowHours.WhenNonZero, "when_non_zero"), (ShowHours.Always, "always"));

internal static class Wire
{
    private static readonly InputKeyConverter InputKeys = new();
    private static readonly ProfileSlotConverter Slots = new();
    private static readonly AccessModeConverter AccessModes = new();

    public static string Of(InputKey v) => InputKeys.ToWire(v);
    public static string Of(ProfileSlot v) => Slots.ToWire(v);
    public static string Of(AccessMode v) => AccessModes.ToWire(v);
}
