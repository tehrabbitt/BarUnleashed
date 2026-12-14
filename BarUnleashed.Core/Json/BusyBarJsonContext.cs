// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Firmware;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Json;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    PropertyNameCaseInsensitive = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    AllowOutOfOrderMetadataProperties = true,
    Converters = [typeof(FlexibleStringConverter)])]
[JsonSerializable(typeof(SuccessResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(VersionInfo))]
[JsonSerializable(typeof(TransportInfo))]
[JsonSerializable(typeof(DeviceStatus))]
[JsonSerializable(typeof(StatusDevice))]
[JsonSerializable(typeof(StatusFirmware))]
[JsonSerializable(typeof(StatusSystem))]
[JsonSerializable(typeof(StatusPower))]
[JsonSerializable(typeof(LogDumpResult))]
[JsonSerializable(typeof(HttpAccessInfo))]
[JsonSerializable(typeof(AccessToken))]
[JsonSerializable(typeof(AccessTokenList))]
[JsonSerializable(typeof(AccessTokenCreateRequest))]
[JsonSerializable(typeof(NameInfo))]
[JsonSerializable(typeof(TimestampInfo))]
[JsonSerializable(typeof(TimezoneInfo))]
[JsonSerializable(typeof(TimezoneList))]
[JsonSerializable(typeof(DisplayBrightnessInfo))]
[JsonSerializable(typeof(AudioVolumeInfo))]
[JsonSerializable(typeof(PlayAudioRequest))]
[JsonSerializable(typeof(DrawRequest))]
[JsonSerializable(typeof(DrawClearRequest))]
[JsonSerializable(typeof(BusySnapshotDocument))]
[JsonSerializable(typeof(BusyProfile))]
[JsonSerializable(typeof(WifiStatus))]
[JsonSerializable(typeof(WifiNetworkList))]
[JsonSerializable(typeof(WifiConnectRequest))]
[JsonSerializable(typeof(BleStatus))]
[JsonSerializable(typeof(SmartHomePairingInfo))]
[JsonSerializable(typeof(SmartHomePairingPayload))]
[JsonSerializable(typeof(SmartHomeSwitchState))]
[JsonSerializable(typeof(StorageList))]
[JsonSerializable(typeof(StorageStatus))]
[JsonSerializable(typeof(UpdateStatus))]
[JsonSerializable(typeof(UpdateChangelog))]
[JsonSerializable(typeof(AutoUpdateSettings))]
[JsonSerializable(typeof(AccountInfo))]
[JsonSerializable(typeof(AccountStatus))]
[JsonSerializable(typeof(AccountLinkCode))]
[JsonSerializable(typeof(AccountBackend))]
[JsonSerializable(typeof(AppList))]
[JsonSerializable(typeof(AppStageResult))]
[JsonSerializable(typeof(AppSettingsDocument))]
[JsonSerializable(typeof(AppRunning))]
[JsonSerializable(typeof(AppQueueList))]
[JsonSerializable(typeof(AppQueueAddRequest))]
[JsonSerializable(typeof(AppQueueAddResult))]
[JsonSerializable(typeof(AppQueueCancelRequest))]
[JsonSerializable(typeof(FirmwareDirectory))]
public sealed partial class BusyBarJsonContext : JsonSerializerContext;
