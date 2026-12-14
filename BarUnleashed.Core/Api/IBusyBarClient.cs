// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Api;

/// <summary>Typed client for the BUSY Bar local HTTP API, grouped by area.</summary>
public interface IBusyBarClient
{
    Uri BaseUri { get; }

    /// <summary>Value for X-API-Token. Null or empty means the header is not sent (required on USB).</summary>
    string? ApiToken { get; set; }

    ISystemApi System { get; }
    IAccessApi Access { get; }
    INameApi Name { get; }
    ITimeApi Time { get; }
    IDisplayApi Display { get; }
    IAudioApi Audio { get; }
    IAssetsApi Assets { get; }
    IScreenApi Screen { get; }
    IInputApi Input { get; }
    ITimerApi Timer { get; }
    IWifiApi Wifi { get; }
    IBleApi Ble { get; }
    ISmartHomeApi SmartHome { get; }
    IStorageApi Storage { get; }
    IUpdateApi Update { get; }
    IAccountApi Account { get; }
    IAppsApi Apps { get; }
}

public interface ISystemApi
{
    /// <summary>GET /api/version (no auth).</summary>
    Task<VersionInfo> GetVersionAsync(CancellationToken ct = default);
    /// <summary>GET /api/transport (no auth).</summary>
    Task<TransportInfo> GetTransportAsync(CancellationToken ct = default);
    /// <summary>GET /api/status</summary>
    Task<DeviceStatus> GetStatusAsync(CancellationToken ct = default);
    /// <summary>GET /api/status/device</summary>
    Task<StatusDevice> GetDeviceAsync(CancellationToken ct = default);
    /// <summary>GET /api/status/firmware</summary>
    Task<StatusFirmware> GetFirmwareAsync(CancellationToken ct = default);
    /// <summary>GET /api/status/system</summary>
    Task<StatusSystem> GetSystemAsync(CancellationToken ct = default);
    /// <summary>GET /api/status/power</summary>
    Task<StatusPower> GetPowerAsync(CancellationToken ct = default);
    /// <summary>POST /api/log_dump?filename=. Returns the path written on the device.</summary>
    Task<LogDumpResult> DumpLogAsync(string? fileName = null, CancellationToken ct = default);
    /// <summary>
    /// Builds the ws:// URI for GET /api/status/ws with x-api-token and x-api-sem-ver in the query when set.
    /// No request is made; the WebSocket itself is handled by the transport layer.
    /// </summary>
    Uri GetStateStreamUri();
}

public interface IAccessApi
{
    /// <summary>GET /api/access (no auth).</summary>
    Task<HttpAccessInfo> GetAsync(CancellationToken ct = default);
    /// <summary>POST /api/access?mode=&amp;key=. <paramref name="key"/> is required for <see cref="AccessMode.Key"/>.</summary>
    Task SetAsync(AccessMode mode, string? key = null, CancellationToken ct = default);
    /// <summary>GET /api/access/tokens</summary>
    Task<AccessTokenList> ListTokensAsync(CancellationToken ct = default);
    /// <summary>POST /api/access/tokens. The returned <see cref="AccessToken.Token"/> is shown only once.</summary>
    Task<AccessToken> CreateTokenAsync(string name, CancellationToken ct = default);
    /// <summary>DELETE /api/access/tokens</summary>
    Task RevokeAllTokensAsync(CancellationToken ct = default);
    /// <summary>DELETE /api/access/tokens/{short_id}</summary>
    Task RevokeTokenAsync(string shortId, CancellationToken ct = default);
}

public interface INameApi
{
    /// <summary>GET /api/name</summary>
    Task<string> GetAsync(CancellationToken ct = default);
    /// <summary>POST /api/name. 1..20 characters.</summary>
    Task SetAsync(string name, CancellationToken ct = default);
}

public interface ITimeApi
{
    /// <summary>GET /api/time, raw reply.</summary>
    Task<TimestampInfo> GetAsync(CancellationToken ct = default);
    /// <summary>GET /api/time parsed to a DateTimeOffset (device local time with offset, 1 s resolution).</summary>
    Task<DateTimeOffset> GetDeviceTimeAsync(CancellationToken ct = default);
    /// <summary>POST /api/time/timestamp?timestamp=, sent as UTC with Z.</summary>
    Task SetAsync(DateTimeOffset time, CancellationToken ct = default);
    /// <summary>GET /api/time/timezone</summary>
    Task<TimezoneInfo> GetTimezoneAsync(CancellationToken ct = default);
    /// <summary>POST /api/time/timezone?timezone=</summary>
    Task SetTimezoneAsync(string name, CancellationToken ct = default);
    /// <summary>GET /api/time/tzlist</summary>
    Task<IReadOnlyList<TimezoneInfo>> GetTimezoneListAsync(CancellationToken ct = default);
}

public interface IDisplayApi
{
    /// <summary>GET /api/display/brightness</summary>
    Task<Brightness> GetBrightnessAsync(CancellationToken ct = default);
    /// <summary>POST /api/display/brightness?value=</summary>
    Task SetBrightnessAsync(Brightness value, CancellationToken ct = default);
}

public interface IAudioApi
{
    /// <summary>GET /api/audio/volume</summary>
    Task<int> GetVolumeAsync(CancellationToken ct = default);
    /// <summary>POST /api/audio/volume?volume=&amp;silent=1. Use silent while dragging a slider.</summary>
    Task SetVolumeAsync(int volume, bool silent = false, CancellationToken ct = default);
    /// <summary>POST /api/audio/play</summary>
    Task PlayAsync(PlayAudioRequest request, CancellationToken ct = default);
    /// <summary>DELETE /api/audio/play. Returns false when nothing was playing (410).</summary>
    Task<bool> StopAsync(CancellationToken ct = default);
}

public interface IAssetsApi
{
    /// <summary>POST /api/assets/upload?application_name=&amp;file=. Stored at /ext/user_assets/{app}/{file}.</summary>
    Task UploadAsync(string applicationName, string file, Stream content, long length, IProgress<long>? progress = null, CancellationToken ct = default);
    /// <summary>DELETE /api/assets/upload?application_name=. Removes the whole directory.</summary>
    Task DeleteAllAsync(string applicationName, CancellationToken ct = default);
    /// <summary>POST /api/display/draw</summary>
    Task DrawAsync(DrawRequest request, CancellationToken ct = default);
    /// <summary>DELETE /api/display/draw. With only an application name the query form is used; with element ids the JSON body form.</summary>
    Task ClearDrawAsync(string? applicationName = null, IReadOnlyList<string>? elementIds = null, CancellationToken ct = default);
}

public interface IScreenApi
{
    /// <summary>GET /api/screen?display=0|1. Returns the decoded raw frame buffer.</summary>
    Task<ScreenFrame> GetFrameAsync(DisplayId display, CancellationToken ct = default);
}

public interface IInputApi
{
    /// <summary>POST /api/input?key=. Emulates one press and release.</summary>
    Task SendKeyAsync(InputKey key, CancellationToken ct = default);
}

public interface ITimerApi
{
    /// <summary>GET /api/busy/snapshot</summary>
    Task<BusySnapshotDocument> GetSnapshotAsync(CancellationToken ct = default);
    /// <summary>PUT /api/busy/snapshot. A 200 does not prove the snapshot was adopted (stale timestamps are ignored).</summary>
    Task SetSnapshotAsync(BusySnapshotDocument snapshot, CancellationToken ct = default);
    /// <summary>GET /api/busy/profiles/{slot}</summary>
    Task<BusyProfile> GetProfileAsync(ProfileSlot slot, CancellationToken ct = default);
    /// <summary>PUT /api/busy/profiles/{slot}</summary>
    Task SetProfileAsync(ProfileSlot slot, BusyProfile profile, CancellationToken ct = default);
}

public interface IWifiApi
{
    /// <summary>GET /api/wifi/status</summary>
    Task<WifiStatus> GetStatusAsync(CancellationToken ct = default);
    /// <summary>GET /api/wifi/networks. Only works while disconnected.</summary>
    Task<WifiNetworkList> ScanAsync(CancellationToken ct = default);
    /// <summary>POST /api/wifi/connect. Blocks until the attempt finishes (uses the long timeout).</summary>
    Task ConnectAsync(WifiConnectRequest request, CancellationToken ct = default);
    /// <summary>POST /api/wifi/disconnect. Also forgets the network.</summary>
    Task DisconnectAsync(CancellationToken ct = default);
}

public interface IBleApi
{
    /// <summary>GET /api/ble/status. A 503 reply is returned as <see cref="BleState.Error"/>.</summary>
    Task<BleStatus> GetStatusAsync(CancellationToken ct = default);
    /// <summary>POST /api/ble/enable</summary>
    Task EnableAsync(CancellationToken ct = default);
    /// <summary>POST /api/ble/disable</summary>
    Task DisableAsync(CancellationToken ct = default);
    /// <summary>DELETE /api/ble/pairing</summary>
    Task ForgetPairingAsync(CancellationToken ct = default);
}

public interface ISmartHomeApi
{
    /// <summary>GET /api/smart_home/pairing</summary>
    Task<SmartHomePairingInfo> GetPairingAsync(CancellationToken ct = default);
    /// <summary>POST /api/smart_home/pairing. Opens the commissioning window.</summary>
    Task<SmartHomePairingPayload> StartPairingAsync(CancellationToken ct = default);
    /// <summary>DELETE /api/smart_home/pairing. Erases all fabrics; the device reboots.</summary>
    Task EraseAllPairingsAsync(CancellationToken ct = default);
    /// <summary>GET /api/smart_home/switch</summary>
    Task<SmartHomeSwitchState> GetSwitchAsync(CancellationToken ct = default);
    /// <summary>POST /api/smart_home/switch</summary>
    Task SetSwitchAsync(SmartHomeSwitchState state, CancellationToken ct = default);
}

public interface IStorageApi
{
    /// <summary>GET /api/storage/list?path=</summary>
    Task<IReadOnlyList<StorageEntry>> ListAsync(string path, CancellationToken ct = default);
    /// <summary>GET /api/storage/read?path=, buffered.</summary>
    Task<byte[]> ReadAsync(string path, CancellationToken ct = default);
    /// <summary>GET /api/storage/read?path=, streamed into <paramref name="destination"/>. Returns the byte count.</summary>
    Task<long> ReadToAsync(string path, Stream destination, IProgress<long>? progress = null, CancellationToken ct = default);
    /// <summary>POST /api/storage/write?path=&amp;append=1</summary>
    Task WriteAsync(string path, Stream content, long length, bool append = false, IProgress<long>? progress = null, CancellationToken ct = default);
    /// <summary>DELETE /api/storage/remove?path= (recursive).</summary>
    Task RemoveAsync(string path, CancellationToken ct = default);
    /// <summary>POST /api/storage/mkdir?path=</summary>
    Task MakeDirectoryAsync(string path, CancellationToken ct = default);
    /// <summary>POST /api/storage/rename?path=&amp;new_path=</summary>
    Task RenameAsync(string path, string newPath, CancellationToken ct = default);
    /// <summary>GET /api/storage/status</summary>
    Task<StorageStatus> GetStatusAsync(CancellationToken ct = default);
}

public interface IUpdateApi
{
    /// <summary>
    /// POST /api/update with the bundle as body. A connection drop after the whole body was sent is reported as
    /// <see cref="FirmwareUploadOutcome.ProbablyAccepted"/>, because the device reboots.
    /// </summary>
    Task<FirmwareUploadResult> UploadAsync(Stream bundle, long length, IProgress<long>? progress = null, CancellationToken ct = default);
    /// <summary>POST /api/update/check (asynchronous on the device).</summary>
    Task CheckAsync(CancellationToken ct = default);
    /// <summary>GET /api/update/status</summary>
    Task<UpdateStatus> GetStatusAsync(CancellationToken ct = default);
    /// <summary>GET /api/update/changelog?version=</summary>
    Task<string> GetChangelogAsync(string version, CancellationToken ct = default);
    /// <summary>POST /api/update/install?version=</summary>
    Task InstallAsync(string version, CancellationToken ct = default);
    /// <summary>POST /api/update/abort_download</summary>
    Task AbortDownloadAsync(CancellationToken ct = default);
    /// <summary>GET /api/update/autoupdate</summary>
    Task<AutoUpdateSettings> GetAutoUpdateAsync(CancellationToken ct = default);
    /// <summary>POST /api/update/autoupdate. Null fields are not sent.</summary>
    Task SetAutoUpdateAsync(AutoUpdateSettings settings, CancellationToken ct = default);
}

public interface IAccountApi
{
    /// <summary>GET /api/account/info</summary>
    Task<AccountInfo> GetInfoAsync(CancellationToken ct = default);
    /// <summary>GET /api/account/status</summary>
    Task<AccountStatus> GetStatusAsync(CancellationToken ct = default);
    /// <summary>POST /api/account/link</summary>
    Task<AccountLinkCode> LinkAsync(CancellationToken ct = default);
    /// <summary>DELETE /api/account</summary>
    Task UnlinkAsync(CancellationToken ct = default);
    /// <summary>GET /api/account/backend</summary>
    Task<AccountBackend> GetBackendAsync(CancellationToken ct = default);
    /// <summary>PUT /api/account/backend</summary>
    Task SetBackendAsync(AccountBackend backend, CancellationToken ct = default);
}

public interface IAppsApi
{
    /// <summary>GET /api/apps/list</summary>
    Task<IReadOnlyList<AppInfo>> ListAsync(CancellationToken ct = default);
    /// <summary>POST /api/apps/stage with the package (tar or tgz) as body.</summary>
    Task<AppStageResult> StageAsync(Stream package, long length, IProgress<long>? progress = null, CancellationToken ct = default);
    /// <summary>POST /api/apps/install?install_key=</summary>
    Task InstallAsync(long installKey, CancellationToken ct = default);
    /// <summary>POST /api/apps/launch?app_id=</summary>
    Task LaunchAsync(string appId, CancellationToken ct = default);
    /// <summary>POST /api/apps/quit</summary>
    Task QuitAsync(CancellationToken ct = default);
    /// <summary>DELETE /api/apps?app_id=</summary>
    Task DeleteAsync(string appId, CancellationToken ct = default);
    /// <summary>GET /api/apps/settings?app_id=</summary>
    Task<AppSettingsDocument> GetSettingsAsync(string appId, CancellationToken ct = default);
    /// <summary>PUT /api/apps/settings?app_id=</summary>
    Task SetSettingsAsync(string appId, AppSettingsDocument settings, CancellationToken ct = default);
    /// <summary>DELETE /api/apps/settings?app_id= (reset to schema defaults).</summary>
    Task ResetSettingsAsync(string appId, CancellationToken ct = default);
    /// <summary>GET /api/apps/running. Returns null when no app is running (404).</summary>
    Task<string?> GetRunningAsync(CancellationToken ct = default);
    /// <summary>GET /api/apps/queue (newer firmware; probe with <see cref="Capabilities.CapabilityProbe"/>).</summary>
    Task<IReadOnlyList<AppQueueItem>> GetQueueAsync(CancellationToken ct = default);
    /// <summary>POST /api/apps/queue</summary>
    Task<AppQueueAddResult> EnqueueAsync(AppQueueAddRequest request, CancellationToken ct = default);
    /// <summary>POST /api/apps/queue/cancel with {item_id}.</summary>
    Task CancelQueueItemAsync(long itemId, CancellationToken ct = default);
    /// <summary>POST /api/apps/queue/cancel with {all:true}.</summary>
    Task CancelAllQueuedAsync(CancellationToken ct = default);
}

public enum FirmwareUploadOutcome { Accepted, ProbablyAccepted }

public sealed record FirmwareUploadResult(FirmwareUploadOutcome Outcome, string? Message, long BytesSent);
