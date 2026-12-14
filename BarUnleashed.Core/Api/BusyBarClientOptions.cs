// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Core.Api;

public sealed record BusyBarClientOptions
{
    /// <summary>When set, sent as X-API-Sem-Ver. Leave null: the device answers 405 on a major mismatch.</summary>
    public string? ApiSemVer { get; init; }

    /// <summary>Default per-request timeout. Set HttpClient.Timeout to Infinite so this one governs.</summary>
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Timeout for calls that block on the device, such as Wi-Fi connect.</summary>
    public TimeSpan LongRequestTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Timeout for uploads. Infinite by default; the device itself aborts after 3 to 5 s without data.</summary>
    public TimeSpan UploadTimeout { get; init; } = Timeout.InfiniteTimeSpan;

    /// <summary>Minimum spacing between request starts. The vendor library limits itself to 2 per second.</summary>
    public TimeSpan MinRequestInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How often a request rejected with 508 "Resource Limit Reached" is retried. Uploads are never retried.</summary>
    public int OverloadRetryCount { get; init; } = 2;

    public TimeSpan OverloadRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Client side size limit for raw uploads (firmware and app packages are limited to 100 MiB by the device).</summary>
    public long MaxUploadBytes { get; init; } = 100L * 1024 * 1024;

    public int UploadBufferSize { get; init; } = 16 * 1024;

    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    public static BusyBarClientOptions Default { get; } = new();
}
