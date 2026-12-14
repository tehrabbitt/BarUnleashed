// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Capabilities;

public enum EndpointSupport
{
    /// <summary>Not determinable from the version alone; probe before use.</summary>
    Unknown,
    Supported,
    Unsupported,
}

/// <summary>
/// What the connected firmware supports, derived from GET /api/version and the minimum version table,
/// plus optional probe results for endpoints whose introduction version is unknown.
/// </summary>
public sealed record DeviceCapabilities
{
    public DeviceCapabilities(ApiVersion? version, bool? appQueueProbe = null)
    {
        Version = version;
        AppQueueProbe = appQueueProbe;
    }

    /// <summary>Null when the version could not be read or parsed; then every versioned feature is reported Unknown.</summary>
    public ApiVersion? Version { get; }

    /// <summary>Result of <see cref="CapabilityProbe.ProbeAppQueueAsync"/>, if run.</summary>
    public bool? AppQueueProbe { get; init; }

    public static DeviceCapabilities FromVersion(string? apiSemver) =>
        new(ApiVersion.TryParse(apiSemver, out var v) ? v : null);

    public static DeviceCapabilities FromVersion(VersionInfo info) => FromVersion(info?.ApiSemver);

    public static DeviceCapabilities Unknown { get; } = new((ApiVersion?)null);

    /// <summary>The firmware's major version is newer than the analysed one: endpoints may have changed.</summary>
    public bool IsNewerMajorThanAnalysed => Version is { } v && v.Major > ApiEndpoints.AnalysedVersion.Major;

    public EndpointSupport Support(ApiEndpointInfo endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.RequiresProbe)
        {
            if (AppQueueProbe is { } p) return p ? EndpointSupport.Supported : EndpointSupport.Unsupported;
            if (Version is not { } pv) return EndpointSupport.Unknown;
            if (endpoint.MinVersion is { } after && pv <= after) return EndpointSupport.Unsupported;
            return pv >= ApiEndpoints.AnalysedVersion ? EndpointSupport.Supported : EndpointSupport.Unknown;
        }
        if (endpoint.MinVersion is not { } min) return EndpointSupport.Supported;
        if (Version is not { } v) return EndpointSupport.Unknown;
        return v >= min ? EndpointSupport.Supported : EndpointSupport.Unsupported;
    }

    public EndpointSupport Support(string method, string pathTemplate) => Support(ApiEndpoints.Get(method, pathTemplate));

    /// <summary>True only when known to be supported.</summary>
    public bool IsSupported(string method, string pathTemplate) => Support(method, pathTemplate) == EndpointSupport.Supported;

    /// <summary>True unless known to be unsupported (use to decide whether to show a feature that degrades gracefully).</summary>
    public bool MayBeSupported(string method, string pathTemplate) => Support(method, pathTemplate) != EndpointSupport.Unsupported;

    public bool Transport => IsSupported("GET", "/api/transport");
    public bool AccessTokens => IsSupported("GET", "/api/access/tokens");
    public bool LogDump => IsSupported("POST", "/api/log_dump");
    public bool DetailedStatus => IsSupported("GET", "/api/status/device") && IsSupported("GET", "/api/status/firmware");
    public bool TimezoneList => IsSupported("GET", "/api/time/tzlist");
    public bool TimerSnapshot => IsSupported("PUT", "/api/busy/snapshot");
    public bool TimerProfiles => IsSupported("PUT", "/api/busy/profiles/{slot}");
    public bool SmartHome => IsSupported("GET", "/api/smart_home/pairing");
    public bool BleForgetPairing => IsSupported("DELETE", "/api/ble/pairing");
    public bool StorageRename => IsSupported("POST", "/api/storage/rename");
    public bool StorageStatus => IsSupported("GET", "/api/storage/status");
    public bool SelfUpdate => IsSupported("POST", "/api/update/check") && IsSupported("POST", "/api/update/install");
    public bool AutoUpdate => IsSupported("GET", "/api/update/autoupdate");
    public bool AccountInfo => IsSupported("GET", "/api/account/info");
    public bool AccountBackend => IsSupported("GET", "/api/account/backend");
    /// <summary>apps/running, apps/queue and apps/queue/cancel (introduced together at an unknown version).</summary>
    public EndpointSupport AppQueue => Support("GET", "/api/apps/queue");
}

public static class CapabilityProbe
{
    /// <summary>Reads /api/version and, when <paramref name="probeNewer"/> is set and the version alone is not conclusive, probes the app queue.</summary>
    public static async Task<DeviceCapabilities> DetectAsync(IBusyBarClient client, bool probeNewer = true, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var caps = DeviceCapabilities.FromVersion(await client.System.GetVersionAsync(ct).ConfigureAwait(false));
        if (probeNewer && caps.AppQueue == EndpointSupport.Unknown)
            caps = caps with { AppQueueProbe = await ProbeAppQueueAsync(client, ct).ConfigureAwait(false) };
        return caps;
    }

    /// <summary>
    /// GET /api/apps/queue: success or a handler specific error (500, 503) means present;
    /// 400 "Bad Request" (no matching handler) or 404 "Not Found" means absent.
    /// </summary>
    public static async Task<bool> ProbeAppQueueAsync(IBusyBarClient client, CancellationToken ct = default)
    {
        try
        {
            await client.Apps.GetQueueAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (BusyBarApiException ex) when (ex.LooksLikeUnsupportedEndpoint)
        {
            return false;
        }
        catch (BusyBarApiException ex) when ((int)ex.StatusCode is 500 or 503)
        {
            return true;
        }
    }
}
