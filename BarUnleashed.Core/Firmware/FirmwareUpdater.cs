// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Firmware;

public static class FirmwareFile
{
    public const long MaxBundleBytes = 100L * 1024 * 1024;

    public static async Task<string> ComputeSha256Async(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    public static async Task<bool> VerifySha256Async(Stream stream, string expectedHex, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHex);
        var actual = await ComputeSha256Async(stream, ct).ConfigureAwait(false);
        return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record UpdatePreflightResult(bool CanUpdate, IReadOnlyList<string> Blockers, int? BatteryCharge);

public static class UpdatePreflight
{
    /// <summary>The device refuses installation below this charge.</summary>
    public const int MinBatteryPercent = 40;

    public static UpdatePreflightResult Evaluate(UpdateStatus? status, StatusPower? power)
    {
        var blockers = new List<string>();
        var charge = power?.BatteryCharge;
        if (charge is { } c && c < MinBatteryPercent)
            blockers.Add($"Battery is at {c} %, at least {MinBatteryPercent} % is required.");
        if (status?.Install?.IsAllowed == false && !(charge is { } c2 && c2 < MinBatteryPercent))
            blockers.Add("The device reports that installation is not allowed right now.");
        if (status?.Install is { } i && IsInstallInProgress(i))
            blockers.Add("An update is already in progress.");
        return new UpdatePreflightResult(blockers.Count == 0, blockers, charge);
    }

    public static bool IsInstallInProgress(UpdateInstallState install) =>
        install.Action is UpdateAction.Download or UpdateAction.ShaVerification or UpdateAction.Unpack or UpdateAction.Prepare or UpdateAction.Apply
        && install.Event is not (UpdateEvent.SessionStop or UpdateEvent.None);

    public static bool IsInstallFailure(UpdateInstallStatus status) =>
        status is not (UpdateInstallStatus.Ok or UpdateInstallStatus.Unknown);
}

public enum FirmwareUpdateStage { Verifying, Preflight, Uploading, Checking, Downloading, Installing, WaitingForReboot, Completed }

public sealed record FirmwareUpdateProgress(FirmwareUpdateStage Stage, long Done = 0, long Total = 0, UpdateStatus? DeviceStatus = null);

public sealed class FirmwareUpdateException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record FirmwareUpdateOptions
{
    public TimeSpan RebootTimeout { get; init; } = TimeSpan.FromMinutes(6);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan CheckTimeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(20);
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

public sealed record FirmwareUpdateResult(long PreviousBootTime, StatusSystem? After, FirmwareUploadOutcome? UploadOutcome);

/// <summary>
/// Update flows from the device model: push a bundle (path B and C) or let the device update itself (path A),
/// then detect the reboot by a changed boot_time. Do not issue other requests while an upload runs.
/// </summary>
public sealed class FirmwareUpdater
{
    private readonly IBusyBarClient _client;
    private readonly FirmwareUpdateOptions _options;

    public FirmwareUpdater(IBusyBarClient client, FirmwareUpdateOptions? options = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? new FirmwareUpdateOptions();
    }

    public async Task<UpdatePreflightResult> PreflightAsync(CancellationToken ct = default)
    {
        var status = await _client.Update.GetStatusAsync(ct).ConfigureAwait(false);
        var power = await _client.System.GetPowerAsync(ct).ConfigureAwait(false);
        return UpdatePreflight.Evaluate(status, power);
    }

    /// <summary>Path C: update from a local file, with optional SHA-256 check (hex) before anything is sent.</summary>
    public async Task<FirmwareUpdateResult> PushFileAsync(string filePath, string? expectedSha256 = null, IProgress<FirmwareUpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        return await PushAsync(fs, fs.Length, expectedSha256, progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Path B: verify (stream must be seekable when a hash is given), preflight, upload, wait for reboot.
    /// </summary>
    public async Task<FirmwareUpdateResult> PushAsync(Stream bundle, long length, string? expectedSha256 = null, IProgress<FirmwareUpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (length <= 0 || length > FirmwareFile.MaxBundleBytes)
            throw new FirmwareUpdateException($"Bundle size {length} is outside 1..{FirmwareFile.MaxBundleBytes} bytes.");

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            if (!bundle.CanSeek) throw new ArgumentException("A seekable stream is required for the SHA-256 check.", nameof(bundle));
            progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Verifying));
            var start = bundle.Position;
            var ok = await FirmwareFile.VerifySha256Async(bundle, expectedSha256, ct).ConfigureAwait(false);
            bundle.Position = start;
            if (!ok) throw new FirmwareUpdateException("SHA-256 of the bundle does not match the expected value.");
        }

        progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Preflight));
        var pre = await PreflightAsync(ct).ConfigureAwait(false);
        if (!pre.CanUpdate) throw new FirmwareUpdateException(string.Join(" ", pre.Blockers));
        var before = await _client.System.GetSystemAsync(ct).ConfigureAwait(false);

        var uploadProgress = progress is null ? null : new InlineProgress<long>(b => progress.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Uploading, b, length)));
        var upload = await _client.Update.UploadAsync(bundle, length, uploadProgress, ct).ConfigureAwait(false);

        var after = await WaitForRebootAsync(before.BootTime ?? 0, progress, ct).ConfigureAwait(false);
        progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Completed));
        return new FirmwareUpdateResult(before.BootTime ?? 0, after, upload.Outcome);
    }

    /// <summary>Path A: the device checks, downloads and installs by itself over its own Wi-Fi.</summary>
    public async Task<FirmwareUpdateResult> SelfUpdateAsync(string? version = null, IProgress<FirmwareUpdateProgress>? progress = null, CancellationToken ct = default)
    {
        var target = version;
        if (target is null)
        {
            progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Checking));
            var check = await CheckForUpdateAsync(ct).ConfigureAwait(false);
            if (check.Status != UpdateCheckStatus.Available || string.IsNullOrEmpty(check.AvailableVersion))
                throw new FirmwareUpdateException($"No update available (check status: {check.Status}).");
            target = check.AvailableVersion;
        }

        progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Preflight));
        var pre = await PreflightAsync(ct).ConfigureAwait(false);
        if (!pre.CanUpdate) throw new FirmwareUpdateException(string.Join(" ", pre.Blockers));
        var before = await _client.System.GetSystemAsync(ct).ConfigureAwait(false);

        await _client.Update.InstallAsync(target, ct).ConfigureAwait(false);

        var deadline = _options.TimeProvider.GetUtcNow() + _options.DownloadTimeout;
        while (_options.TimeProvider.GetUtcNow() < deadline)
        {
            await Task.Delay(_options.PollInterval, _options.TimeProvider, ct).ConfigureAwait(false);
            UpdateStatus status;
            try { status = await _client.Update.GetStatusAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException) { break; }

            var i = status.Install;
            if (i is not null && UpdatePreflight.IsInstallFailure(i.Status))
                throw new FirmwareUpdateException($"Device reported update failure: {i.Status} {i.Detail}".Trim());
            var stage = i?.Action == UpdateAction.Download ? FirmwareUpdateStage.Downloading : FirmwareUpdateStage.Installing;
            progress?.Report(new FirmwareUpdateProgress(stage, i?.Download?.ReceivedBytes ?? 0, i?.Download?.TotalBytes ?? 0, status));
            if (i?.Action == UpdateAction.Apply) break;
        }

        var after = await WaitForRebootAsync(before.BootTime ?? 0, progress, ct).ConfigureAwait(false);
        progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.Completed));
        return new FirmwareUpdateResult(before.BootTime ?? 0, after, null);
    }

    /// <summary>POST /api/update/check, then poll until the check finishes or the timeout passes.</summary>
    public async Task<UpdateCheckState> CheckForUpdateAsync(CancellationToken ct = default)
    {
        await _client.Update.CheckAsync(ct).ConfigureAwait(false);
        var deadline = _options.TimeProvider.GetUtcNow() + _options.CheckTimeout;
        UpdateCheckState? last = null;
        while (_options.TimeProvider.GetUtcNow() < deadline)
        {
            await Task.Delay(_options.PollInterval, _options.TimeProvider, ct).ConfigureAwait(false);
            last = (await _client.Update.GetStatusAsync(ct).ConfigureAwait(false)).Check;
            if (last is { Event: not UpdateCheckEvent.Start, Status: UpdateCheckStatus.Available or UpdateCheckStatus.NotAvailable or UpdateCheckStatus.Failure })
                return last;
        }
        return last ?? new UpdateCheckState();
    }

    /// <summary>Polls GET /api/status/system until boot_time differs from <paramref name="previousBootTime"/>. Connection errors while rebooting are expected.</summary>
    public async Task<StatusSystem> WaitForRebootAsync(long previousBootTime, IProgress<FirmwareUpdateProgress>? progress = null, CancellationToken ct = default)
    {
        progress?.Report(new FirmwareUpdateProgress(FirmwareUpdateStage.WaitingForReboot));
        var tp = _options.TimeProvider;
        var deadline = tp.GetUtcNow() + _options.RebootTimeout;
        while (tp.GetUtcNow() < deadline)
        {
            await Task.Delay(_options.PollInterval, tp, ct).ConfigureAwait(false);
            try
            {
                var s = await _client.System.GetSystemAsync(ct).ConfigureAwait(false);
                if (RebootDetector.HasRebooted(previousBootTime, s)) return s;
            }
            catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException or BusyBarApiException)
            {
            }
        }
        throw new FirmwareUpdateException("The device did not come back with a new boot time before the timeout.");
    }
}

public static class RebootDetector
{
    public static bool HasRebooted(long previousBootTime, StatusSystem current) =>
        current.BootTime is { } b && b != previousBootTime;
}

internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
