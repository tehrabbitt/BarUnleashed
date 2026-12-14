// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Json;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Api;

/// <summary>
/// Typed client for every endpoint of the BUSY Bar HTTP API. Thread safe; share one instance per device.
/// For USB pass <c>apiToken: null</c>: a token sent over USB is checked and a wrong one gives 403.
/// </summary>
public sealed class BusyBarClient : IBusyBarClient
{
    /// <summary>Fixed address of a bar attached over USB (CDC-NCM).</summary>
    public static readonly Uri UsbBaseUri = new("http://10.0.4.20/");

    private readonly BusyBarHttp _core;

    public BusyBarClient(HttpClient http, Uri baseUri, string? apiToken = null)
        : this(http, baseUri, apiToken, BusyBarClientOptions.Default)
    {
    }

    public BusyBarClient(HttpClient http, Uri baseUri, string? apiToken, BusyBarClientOptions options)
    {
        _core = new BusyBarHttp(http, baseUri, apiToken, options);
        System = new SystemApi(_core);
        Access = new AccessApi(_core);
        Name = new NameApi(_core);
        Time = new TimeApi(_core);
        Display = new DisplayApi(_core);
        Audio = new AudioApi(_core);
        Assets = new AssetsApi(_core);
        Screen = new ScreenApi(_core);
        Input = new InputApi(_core);
        Timer = new TimerApi(_core);
        Wifi = new WifiApi(_core);
        Ble = new BleApi(_core);
        SmartHome = new SmartHomeApi(_core);
        Storage = new StorageApi(_core);
        Update = new UpdateApi(_core);
        Account = new AccountApi(_core);
        Apps = new AppsApi(_core);
    }

    public Uri BaseUri => _core.BaseUri;
    public string? ApiToken { get => _core.ApiToken; set => _core.ApiToken = value; }
    public BusyBarClientOptions Options => _core.Options;

    public ISystemApi System { get; }
    public IAccessApi Access { get; }
    public INameApi Name { get; }
    public ITimeApi Time { get; }
    public IDisplayApi Display { get; }
    public IAudioApi Audio { get; }
    public IAssetsApi Assets { get; }
    public IScreenApi Screen { get; }
    public IInputApi Input { get; }
    public ITimerApi Timer { get; }
    public IWifiApi Wifi { get; }
    public IBleApi Ble { get; }
    public ISmartHomeApi SmartHome { get; }
    public IStorageApi Storage { get; }
    public IUpdateApi Update { get; }
    public IAccountApi Account { get; }
    public IAppsApi Apps { get; }

    internal static void CheckUpload(BusyBarHttp core, Stream content, long length)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > core.Options.MaxUploadBytes)
            throw new ArgumentOutOfRangeException(nameof(length), length, $"Upload exceeds the limit of {core.Options.MaxUploadBytes} bytes.");
        if (content.CanSeek && content.Length - content.Position < length)
            throw new ArgumentException("The stream holds fewer bytes than the declared length.", nameof(content));
    }

    internal static async Task UploadAsync(BusyBarHttp core, string pathAndQuery, Stream content, long length, IProgress<long>? progress, CancellationToken ct)
    {
        CheckUpload(core, content, length);
        using var body = new ProgressStreamContent(content, length, progress, core.Options.UploadBufferSize);
        using var resp = await core.SendAsync(HttpMethod.Post, pathAndQuery, () => body, RequestKind.Upload, ct).ConfigureAwait(false);
    }
}

internal sealed class SystemApi(BusyBarHttp core) : ISystemApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<VersionInfo> GetVersionAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/version", J.VersionInfo, ct);
    public Task<TransportInfo> GetTransportAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/transport", J.TransportInfo, ct);
    public Task<DeviceStatus> GetStatusAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/status", J.DeviceStatus, ct);
    public Task<StatusDevice> GetDeviceAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/status/device", J.StatusDevice, ct);
    public Task<StatusFirmware> GetFirmwareAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/status/firmware", J.StatusFirmware, ct);
    public Task<StatusSystem> GetSystemAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/status/system", J.StatusSystem, ct);
    public Task<StatusPower> GetPowerAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/status/power", J.StatusPower, ct);

    public Task<LogDumpResult> DumpLogAsync(string? fileName = null, CancellationToken ct = default) =>
        core.SendForJsonAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/log_dump", ("filename", fileName)), J.LogDumpResult, ct, RequestKind.Long);

    public Uri GetStateStreamUri()
    {
        var path = BusyBarHttp.BuildPath("/api/status/ws",
            ("x-api-token", string.IsNullOrEmpty(core.ApiToken) ? null : core.ApiToken),
            ("x-api-sem-ver", string.IsNullOrEmpty(core.Options.ApiSemVer) ? null : core.Options.ApiSemVer));
        var http = core.ResolveUri(path);
        var b = new UriBuilder(http) { Scheme = http.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" };
        if (http.IsDefaultPort) b.Port = -1;
        return b.Uri;
    }
}

internal sealed class AccessApi(BusyBarHttp core) : IAccessApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<HttpAccessInfo> GetAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/access", J.HttpAccessInfo, ct);

    public Task SetAsync(AccessMode mode, string? key = null, CancellationToken ct = default)
    {
        if (mode == AccessMode.Key && !AccessKeys.IsValidKey(key))
            throw new ArgumentException("Access key must be 4 to 10 digits.", nameof(key));
        return core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/access", ("mode", Wire.Of(mode)), ("key", key)), ct);
    }

    public Task<AccessTokenList> ListTokensAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/access/tokens", J.AccessTokenList, ct);

    public Task<AccessToken> CreateTokenAsync(string name, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return core.SendJsonAsync(HttpMethod.Post, "/api/access/tokens", new AccessTokenCreateRequest { Name = name },
            J.AccessTokenCreateRequest, J.AccessToken, ct);
    }

    public Task RevokeAllTokensAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, "/api/access/tokens", ct);

    public Task RevokeTokenAsync(string shortId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortId);
        return core.SendNoResultAsync(HttpMethod.Delete, "/api/access/tokens/" + Uri.EscapeDataString(shortId), ct);
    }
}

public static class AccessKeys
{
    // Firmware before API 29 accepts digits only, 4 to 10. Newer firmware also takes letters and up to 32.
    // The app uses the rule every firmware accepts.
    public const int MinLength = 4;
    public const int MaxLength = 10;

    public static bool IsValidKey(string? key) =>
        key is { Length: >= MinLength and <= MaxLength } && key.All(char.IsAsciiDigit);
}

internal sealed class NameApi(BusyBarHttp core) : INameApi
{
    public const int MaxLength = 20;
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public async Task<string> GetAsync(CancellationToken ct = default) =>
        (await core.GetJsonAsync("/api/name", J.NameInfo, ct).ConfigureAwait(false)).Name;

    public Task SetAsync(string name, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/name", new NameInfo { Name = name }, J.NameInfo, ct);
    }
}

internal sealed class TimeApi(BusyBarHttp core) : ITimeApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<TimestampInfo> GetAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/time", J.TimestampInfo, ct);

    public async Task<DateTimeOffset> GetDeviceTimeAsync(CancellationToken ct = default)
    {
        var info = await GetAsync(ct).ConfigureAwait(false);
        return DeviceTimeFormat.Parse(info.Timestamp);
    }

    public Task SetAsync(DateTimeOffset time, CancellationToken ct = default) =>
        core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/time/timestamp", ("timestamp", DeviceTimeFormat.Format(time))), ct);

    public Task<TimezoneInfo> GetTimezoneAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/time/timezone", J.TimezoneInfo, ct);

    public Task SetTimezoneAsync(string name, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/time/timezone", ("timezone", name)), ct);
    }

    public async Task<IReadOnlyList<TimezoneInfo>> GetTimezoneListAsync(CancellationToken ct = default) =>
        (await core.GetJsonAsync("/api/time/tzlist", J.TimezoneList, ct).ConfigureAwait(false)).List;
}

public static class DeviceTimeFormat
{
    public static DateTimeOffset Parse(string timestamp) =>
        DateTimeOffset.Parse(timestamp.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    public static string Format(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

internal sealed class DisplayApi(BusyBarHttp core) : IDisplayApi
{
    public async Task<Brightness> GetBrightnessAsync(CancellationToken ct = default) =>
        Brightness.Parse((await core.GetJsonAsync("/api/display/brightness", BusyBarJsonContext.Default.DisplayBrightnessInfo, ct).ConfigureAwait(false)).Value);

    public Task SetBrightnessAsync(Brightness value, CancellationToken ct = default) =>
        core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/display/brightness", ("value", value.ToWire())), ct);
}

internal sealed class AudioApi(BusyBarHttp core) : IAudioApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public async Task<int> GetVolumeAsync(CancellationToken ct = default) =>
        (await core.GetJsonAsync("/api/audio/volume", J.AudioVolumeInfo, ct).ConfigureAwait(false)).Volume;

    public Task SetVolumeAsync(int volume, bool silent = false, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(volume, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(volume, 100);
        return core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/audio/volume",
            ("volume", volume.ToString(CultureInfo.InvariantCulture)), ("silent", silent ? "1" : null)), ct);
    }

    public Task PlayAsync(PlayAudioRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((request.Path is null) == (request.StockPath is null))
            throw new ArgumentException("Exactly one of Path or StockPath must be set.", nameof(request));
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/audio/play", request, J.PlayAudioRequest, ct);
    }

    public async Task<bool> StopAsync(CancellationToken ct = default)
    {
        try
        {
            await core.SendNoResultAsync(HttpMethod.Delete, "/api/audio/play", ct, RequestKind.Long).ConfigureAwait(false);
            return true;
        }
        catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.Gone)
        {
            return false;
        }
    }
}

internal sealed class AssetsApi(BusyBarHttp core) : IAssetsApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task UploadAsync(string applicationName, string file, Stream content, long length, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        if (!DrawRules.IsValidApplicationName(applicationName))
            throw new ArgumentException("Invalid application name.", nameof(applicationName));
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        return BusyBarClient.UploadAsync(core, BusyBarHttp.BuildPath("/api/assets/upload", ("application_name", applicationName), ("file", file)),
            content, length, progress, ct);
    }

    public Task DeleteAllAsync(string applicationName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        return core.SendNoResultAsync(HttpMethod.Delete, BusyBarHttp.BuildPath("/api/assets/upload", ("application_name", applicationName)), ct);
    }

    public Task DrawAsync(DrawRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/display/draw", request, J.DrawRequest, ct);
    }

    public Task ClearDrawAsync(string? applicationName = null, IReadOnlyList<string>? elementIds = null, CancellationToken ct = default)
    {
        if (elementIds is null)
            return core.SendNoResultAsync(HttpMethod.Delete, BusyBarHttp.BuildPath("/api/display/draw", ("application_name", applicationName)), ct);
        var body = new DrawClearRequest { ApplicationName = applicationName, ElementIds = [.. elementIds] };
        return core.SendJsonNoResultAsync(HttpMethod.Delete, "/api/display/draw", body, J.DrawClearRequest, ct);
    }
}

internal sealed class ScreenApi(BusyBarHttp core) : IScreenApi
{
    public async Task<ScreenFrame> GetFrameAsync(DisplayId display, CancellationToken ct = default)
    {
        var path = BusyBarHttp.BuildPath("/api/screen", ("display", ((int)display).ToString(CultureInfo.InvariantCulture)));
        using var resp = await core.SendAsync(HttpMethod.Get, path, null, RequestKind.Normal, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ScreenFrameDecoder.Decode(display, text);
    }
}

public static class ScreenFrameDecoder
{
    public static ScreenFrame Decode(DisplayId display, string base64)
    {
        var clean = new string(base64.Where(c => !char.IsWhiteSpace(c) && c != '"').ToArray());
        var data = Convert.FromBase64String(clean);
        var (w, h) = display == DisplayId.Front
            ? (DisplayGeometry.FrontWidth, DisplayGeometry.FrontHeight)
            : (DisplayGeometry.BackWidth, DisplayGeometry.BackHeight);
        return new ScreenFrame(display, w, h, data);
    }
}

internal sealed class InputApi(BusyBarHttp core) : IInputApi
{
    public Task SendKeyAsync(InputKey key, CancellationToken ct = default) =>
        core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/input", ("key", Wire.Of(key))), ct);
}

internal sealed class TimerApi(BusyBarHttp core) : ITimerApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<BusySnapshotDocument> GetSnapshotAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/busy/snapshot", J.BusySnapshotDocument, ct);

    public Task SetSnapshotAsync(BusySnapshotDocument snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return core.SendJsonNoResultAsync(HttpMethod.Put, "/api/busy/snapshot", snapshot, J.BusySnapshotDocument, ct);
    }

    public Task<BusyProfile> GetProfileAsync(ProfileSlot slot, CancellationToken ct = default) =>
        core.GetJsonAsync("/api/busy/profiles/" + Wire.Of(slot), J.BusyProfile, ct);

    public Task SetProfileAsync(ProfileSlot slot, BusyProfile profile, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return core.SendJsonNoResultAsync(HttpMethod.Put, "/api/busy/profiles/" + Wire.Of(slot), profile, J.BusyProfile, ct);
    }
}

internal sealed class WifiApi(BusyBarHttp core) : IWifiApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<WifiStatus> GetStatusAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/wifi/status", J.WifiStatus, ct);
    public Task<WifiNetworkList> ScanAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/wifi/networks", J.WifiNetworkList, ct, RequestKind.Long);

    public Task ConnectAsync(WifiConnectRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrEmpty(request.Ssid)) throw new ArgumentException("SSID must not be empty.", nameof(request));
        if (request.Security is WifiSecurity.Unknown or WifiSecurity.Unsupported)
            throw new ArgumentException("A concrete security mode is required.", nameof(request));
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/wifi/connect", request with { Password = request.Password ?? "" },
            J.WifiConnectRequest, ct, RequestKind.Long);
    }

    public Task DisconnectAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/wifi/disconnect", ct);
}

internal sealed class BleApi(BusyBarHttp core) : IBleApi
{
    public async Task<BleStatus> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            return await core.GetJsonAsync("/api/ble/status", BusyBarJsonContext.Default.BleStatus, ct).ConfigureAwait(false);
        }
        catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            return new BleStatus { Status = BleState.Error };
        }
    }

    public Task EnableAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/ble/enable", ct);
    public Task DisableAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/ble/disable", ct);
    public Task ForgetPairingAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, "/api/ble/pairing", ct);
}

internal sealed class SmartHomeApi(BusyBarHttp core) : ISmartHomeApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<SmartHomePairingInfo> GetPairingAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/smart_home/pairing", J.SmartHomePairingInfo, ct);
    public Task<SmartHomePairingPayload> StartPairingAsync(CancellationToken ct = default) =>
        core.SendForJsonAsync(HttpMethod.Post, "/api/smart_home/pairing", J.SmartHomePairingPayload, ct);
    public Task EraseAllPairingsAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, "/api/smart_home/pairing", ct);
    public Task<SmartHomeSwitchState> GetSwitchAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/smart_home/switch", J.SmartHomeSwitchState, ct);

    public Task SetSwitchAsync(SmartHomeSwitchState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.State is null && state.Startup is null or SwitchStartup.Unknown)
            throw new ArgumentException("Set State, Startup or both.", nameof(state));
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/smart_home/switch", state, J.SmartHomeSwitchState, ct);
    }
}

internal sealed class StorageApi(BusyBarHttp core) : IStorageApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public async Task<IReadOnlyList<StorageEntry>> ListAsync(string path, CancellationToken ct = default) =>
        (await core.GetJsonAsync(P("/api/storage/list", path), J.StorageList, ct).ConfigureAwait(false)).List;

    public async Task<byte[]> ReadAsync(string path, CancellationToken ct = default)
    {
        using var resp = await core.SendAsync(HttpMethod.Get, P("/api/storage/read", path), null, RequestKind.Long, ct).ConfigureAwait(false);
        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task<long> ReadToAsync(string path, Stream destination, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var resp = await core.SendAsync(HttpMethod.Get, P("/api/storage/read", path), null, RequestKind.Long, ct,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[16 * 1024];
        long total = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            total += read;
            progress?.Report(total);
        }
        return total;
    }

    public Task WriteAsync(string path, Stream content, long length, bool append = false, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        StoragePaths.Validate(path);
        return BusyBarClient.UploadAsync(core, BusyBarHttp.BuildPath("/api/storage/write", ("path", path), ("append", append ? "1" : null)),
            content, length, progress, ct);
    }

    public Task RemoveAsync(string path, CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, P("/api/storage/remove", path), ct, RequestKind.Long);
    public Task MakeDirectoryAsync(string path, CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, P("/api/storage/mkdir", path), ct);

    public Task RenameAsync(string path, string newPath, CancellationToken ct = default)
    {
        StoragePaths.Validate(path);
        StoragePaths.Validate(newPath);
        return core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/storage/rename", ("path", path), ("new_path", newPath)), ct);
    }

    public Task<StorageStatus> GetStatusAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/storage/status", J.StorageStatus, ct);

    private static string P(string endpoint, string path)
    {
        StoragePaths.Validate(path);
        return BusyBarHttp.BuildPath(endpoint, ("path", path));
    }
}

/// <summary>Client side check of the device's storage path rules.</summary>
public static class StoragePaths
{
    public const int MaxLength = 255;
    public const string Root = "/ext";
    public const string UserAssets = "/ext/user_assets";
    public const string DrawToolStatuses = "/ext/user_assets/draw_tool";

    public static bool IsValid(string? path) =>
        path is not null
        && path.Length <= MaxLength
        && (path == Root || path.StartsWith(Root + "/", StringComparison.Ordinal))
        && !path.Contains("..", StringComparison.Ordinal)
        && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/');

    public static void Validate(string? path)
    {
        if (!IsValid(path))
            throw new ArgumentException($"Invalid device path '{path}'. Paths start with /ext and contain only letters, digits, '.', '_', '-' and '/'.", nameof(path));
    }

    /// <summary>True for paths a file manager should allow changing by default.</summary>
    public static bool IsUserWritable(string path) =>
        path == UserAssets || path.StartsWith(UserAssets + "/", StringComparison.Ordinal);
}

internal sealed class UpdateApi(BusyBarHttp core) : IUpdateApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public async Task<FirmwareUploadResult> UploadAsync(Stream bundle, long length, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        BusyBarClient.CheckUpload(core, bundle, length);
        if (length == 0) throw new ArgumentOutOfRangeException(nameof(length), "Update bundle is empty.");
        using var body = new ProgressStreamContent(bundle, length, progress, core.Options.UploadBufferSize);
        try
        {
            using var resp = await core.SendAsync(HttpMethod.Post, "/api/update", () => body, RequestKind.Upload, ct).ConfigureAwait(false);
            SuccessResponse? ok = null;
            try { ok = await core.ReadJsonAsync(resp, J.SuccessResponse, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is BusyBarApiException or IOException or HttpRequestException) { }
            return new FirmwareUploadResult(FirmwareUploadOutcome.Accepted, ok?.Message, body.BytesWritten);
        }
        catch (Exception ex) when (body.Completed && ex is BusyBarConnectionException or BusyBarTimeoutException or IOException)
        {
            return new FirmwareUploadResult(FirmwareUploadOutcome.ProbablyAccepted, null, body.BytesWritten);
        }
    }

    public Task CheckAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/update/check", ct);
    public Task<UpdateStatus> GetStatusAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/update/status", J.UpdateStatus, ct);

    public async Task<string> GetChangelogAsync(string version, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return (await core.GetJsonAsync(BusyBarHttp.BuildPath("/api/update/changelog", ("version", version)), J.UpdateChangelog, ct).ConfigureAwait(false)).Changelog;
    }

    public Task InstallAsync(string version, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/update/install", ("version", version)), ct);
    }

    public Task AbortDownloadAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/update/abort_download", ct);
    public Task<AutoUpdateSettings> GetAutoUpdateAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/update/autoupdate", J.AutoUpdateSettings, ct);

    public Task SetAutoUpdateAsync(AutoUpdateSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return core.SendJsonNoResultAsync(HttpMethod.Post, "/api/update/autoupdate", settings, J.AutoUpdateSettings, ct);
    }
}

internal sealed class AccountApi(BusyBarHttp core) : IAccountApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public Task<AccountInfo> GetInfoAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/account/info", J.AccountInfo, ct);
    public Task<AccountStatus> GetStatusAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/account/status", J.AccountStatus, ct);
    public Task<AccountLinkCode> LinkAsync(CancellationToken ct = default) => core.SendForJsonAsync(HttpMethod.Post, "/api/account/link", J.AccountLinkCode, ct);
    public Task UnlinkAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, "/api/account", ct);
    public Task<AccountBackend> GetBackendAsync(CancellationToken ct = default) => core.GetJsonAsync("/api/account/backend", J.AccountBackend, ct);

    public Task SetBackendAsync(AccountBackend backend, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(backend);
        return core.SendJsonNoResultAsync(HttpMethod.Put, "/api/account/backend", backend, J.AccountBackend, ct);
    }
}

internal sealed class AppsApi(BusyBarHttp core) : IAppsApi
{
    private static readonly BusyBarJsonContext J = BusyBarJsonContext.Default;

    public async Task<IReadOnlyList<AppInfo>> ListAsync(CancellationToken ct = default) =>
        (await core.GetJsonAsync("/api/apps/list", J.AppList, ct).ConfigureAwait(false)).Apps;

    public async Task<AppStageResult> StageAsync(Stream package, long length, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        BusyBarClient.CheckUpload(core, package, length);
        using var body = new ProgressStreamContent(package, length, progress, core.Options.UploadBufferSize);
        using var resp = await core.SendAsync(HttpMethod.Post, "/api/apps/stage", () => body, RequestKind.Upload, ct).ConfigureAwait(false);
        return await core.ReadJsonAsync(resp, J.AppStageResult, ct).ConfigureAwait(false);
    }

    public Task InstallAsync(long installKey, CancellationToken ct = default) =>
        core.SendNoResultAsync(HttpMethod.Post, BusyBarHttp.BuildPath("/api/apps/install", ("install_key", installKey.ToString(CultureInfo.InvariantCulture))), ct, RequestKind.Long);

    public Task LaunchAsync(string appId, CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, A("/api/apps/launch", appId), ct);
    public Task QuitAsync(CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Post, "/api/apps/quit", ct);
    public Task DeleteAsync(string appId, CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, A("/api/apps", appId), ct, RequestKind.Long);
    public Task<AppSettingsDocument> GetSettingsAsync(string appId, CancellationToken ct = default) => core.GetJsonAsync(A("/api/apps/settings", appId), J.AppSettingsDocument, ct);

    public Task SetSettingsAsync(string appId, AppSettingsDocument settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return core.SendJsonNoResultAsync(HttpMethod.Put, A("/api/apps/settings", appId), settings, J.AppSettingsDocument, ct);
    }

    public Task ResetSettingsAsync(string appId, CancellationToken ct = default) => core.SendNoResultAsync(HttpMethod.Delete, A("/api/apps/settings", appId), ct);

    public async Task<string?> GetRunningAsync(CancellationToken ct = default)
    {
        try
        {
            return (await core.GetJsonAsync("/api/apps/running", J.AppRunning, ct).ConfigureAwait(false)).AppId;
        }
        catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<AppQueueItem>> GetQueueAsync(CancellationToken ct = default) =>
        (await core.GetJsonAsync("/api/apps/queue", J.AppQueueList, ct).ConfigureAwait(false)).Result;

    public Task<AppQueueAddResult> EnqueueAsync(AppQueueAddRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Operations.Count is < 1 or > 100)
            throw new ArgumentException("1 to 100 operations are required.", nameof(request));
        return core.SendJsonAsync(HttpMethod.Post, "/api/apps/queue", request, J.AppQueueAddRequest, J.AppQueueAddResult, ct);
    }

    public Task CancelQueueItemAsync(long itemId, CancellationToken ct = default) =>
        core.SendJsonNoResultAsync(HttpMethod.Post, "/api/apps/queue/cancel", new AppQueueCancelRequest { ItemId = itemId }, J.AppQueueCancelRequest, ct);

    public Task CancelAllQueuedAsync(CancellationToken ct = default) =>
        core.SendJsonNoResultAsync(HttpMethod.Post, "/api/apps/queue/cancel", new AppQueueCancelRequest { All = true }, J.AppQueueCancelRequest, ct);

    private static string A(string endpoint, string appId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        return BusyBarHttp.BuildPath(endpoint, ("app_id", appId));
    }
}
