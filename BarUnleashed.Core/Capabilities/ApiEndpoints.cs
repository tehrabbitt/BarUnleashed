// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Core.Capabilities;

public enum ApiAuth
{
    /// <summary>Always allowed (version, access, transport).</summary>
    None,
    /// <summary>Standard rule: free on USB, access mode or token on Wi-Fi.</summary>
    Standard,
    /// <summary>Standard, but refused (403) when the caller authenticated with a minted token.</summary>
    NotWithMintedToken,
}

/// <param name="MinApiSemver">Minimum API version; null means present in every known version.</param>
/// <param name="MinIsInferred">The minimum was inferred, not documented.</param>
/// <param name="RequiresProbe">Added after <paramref name="MinApiSemver"/> at an unknown version; probe before use.</param>
/// <param name="LocalOnly">Blocked through the cloud proxy (works on USB, Wi-Fi and BLE).</param>
/// <param name="IsUpload">Raw binary request body.</param>
/// <param name="IsWebSocket">WebSocket upgrade endpoint.</param>
public sealed record ApiEndpointInfo(
    string Method, string Path, string? MinApiSemver, bool MinIsInferred, bool RequiresProbe,
    ApiAuth Auth, bool LocalOnly, bool IsUpload, bool IsWebSocket)
{
    public ApiVersion? MinVersion => MinApiSemver is null ? null : ApiVersion.Parse(MinApiSemver);
}

/// <summary>All 85 endpoints of the analysed firmware (API 29.1.0), generated from the specification table.</summary>
public static class ApiEndpoints
{
    /// <summary>API version of the firmware the specification was written against.</summary>
    public static readonly ApiVersion AnalysedVersion = new(29, 1, 0);

    public static IReadOnlyList<ApiEndpointInfo> All { get; } =
    [
        new("GET", "/api/version", "0.3.0", true, false, ApiAuth.None, false, false, false),
        new("GET", "/api/transport", "18.3.0", false, false, ApiAuth.None, false, false, false),
        new("GET", "/api/access", null, false, false, ApiAuth.None, false, false, false),
        new("POST", "/api/access", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/access/tokens", "27.5.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/access/tokens", "27.5.0", false, false, ApiAuth.NotWithMintedToken, false, false, false),
        new("DELETE", "/api/access/tokens", "27.5.0", false, false, ApiAuth.NotWithMintedToken, false, false, false),
        new("DELETE", "/api/access/tokens/{short_id}", "27.5.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/name", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/name", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status/device", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status/firmware", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status/system", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status/power", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/status/ws", null, false, false, ApiAuth.Standard, true, false, true),
        new("POST", "/api/log_dump", "25.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/time", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/time/timestamp", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/time/timezone", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/time/timezone", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/time/tzlist", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/display/brightness", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/display/brightness", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/audio/volume", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/audio/volume", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/audio/play", null, false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/audio/play", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/assets/upload", null, false, false, ApiAuth.Standard, false, true, false),
        new("DELETE", "/api/assets/upload", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/display/draw", null, false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/display/draw", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/screen", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/input", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/busy/snapshot", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("PUT", "/api/busy/snapshot", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/busy/profiles/{slot}", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("PUT", "/api/busy/profiles/{slot}", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/wifi/status", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/wifi/networks", null, false, false, ApiAuth.Standard, true, false, false),
        new("POST", "/api/wifi/connect", null, false, false, ApiAuth.Standard, true, false, false),
        new("POST", "/api/wifi/disconnect", null, false, false, ApiAuth.Standard, true, false, false),
        new("GET", "/api/ble/status", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/ble/enable", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/ble/disable", null, false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/ble/pairing", "1.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/smart_home/pairing", "18.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/smart_home/pairing", "18.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/smart_home/pairing", "18.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/smart_home/switch", "18.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/smart_home/switch", "18.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/storage/list", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/storage/read", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/storage/write", null, false, false, ApiAuth.Standard, false, true, false),
        new("DELETE", "/api/storage/remove", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/storage/mkdir", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/storage/rename", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/storage/status", "0.3.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/update", null, false, false, ApiAuth.Standard, true, true, false),
        new("POST", "/api/update/check", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/update/status", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/update/changelog", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/update/install", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/update/abort_download", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/update/autoupdate", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/update/autoupdate", "11.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/account/info", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/account/status", "4.1.0", false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/account/link", "1.0.0", false, false, ApiAuth.Standard, true, false, false),
        new("DELETE", "/api/account", "1.0.0", false, false, ApiAuth.Standard, true, false, false),
        new("GET", "/api/account/backend", "23.0.0", false, false, ApiAuth.Standard, false, false, false),
        new("PUT", "/api/account/backend", "23.0.0", false, false, ApiAuth.Standard, true, false, false),
        new("GET", "/api/apps/list", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/apps/stage", null, false, false, ApiAuth.Standard, true, true, false),
        new("POST", "/api/apps/install", null, false, false, ApiAuth.Standard, true, false, false),
        new("POST", "/api/apps/launch", null, false, false, ApiAuth.Standard, false, false, false),
        new("POST", "/api/apps/quit", null, false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/apps", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/apps/settings", null, false, false, ApiAuth.Standard, false, false, false),
        new("PUT", "/api/apps/settings", null, false, false, ApiAuth.Standard, false, false, false),
        new("DELETE", "/api/apps/settings", null, false, false, ApiAuth.Standard, false, false, false),
        new("GET", "/api/apps/running", "27.14.0", true, true, ApiAuth.Standard, false, false, false),
        new("GET", "/api/apps/queue", "27.14.0", true, true, ApiAuth.Standard, false, false, false),
        new("POST", "/api/apps/queue", "27.14.0", true, true, ApiAuth.Standard, false, false, false),
        new("POST", "/api/apps/queue/cancel", "27.14.0", true, true, ApiAuth.Standard, false, false, false),
    ];

    private static readonly Dictionary<(string, string), ApiEndpointInfo> ByKey =
        All.ToDictionary(e => (e.Method, e.Path), e => e);

    /// <summary>Finds an endpoint by method and path template (for example "/api/busy/profiles/{slot}").</summary>
    public static ApiEndpointInfo? Find(string method, string path) =>
        ByKey.TryGetValue((method.ToUpperInvariant(), path), out var e) ? e : null;

    public static ApiEndpointInfo Get(string method, string path) =>
        Find(method, path) ?? throw new KeyNotFoundException($"Unknown endpoint {method} {path}.");
}
