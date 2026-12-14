// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Timer;

/// <param name="Sent">The document that was written.</param>
/// <param name="Current">The snapshot read back after the write (null when read back was disabled or failed).</param>
/// <param name="Confirmed">True when the read back carries a timestamp at least as new as <paramref name="Sent"/> and the same type.</param>
public sealed record TimerCommandResult(BusySnapshotDocument Sent, BusySnapshotDocument? Current, bool Confirmed);

/// <summary>
/// Runs timer commands against a device: reads the current snapshot, builds the new one with
/// <see cref="TimerController"/>, writes it, and reads back to confirm (the device answers 200 even when it ignores a stale write).
/// </summary>
public sealed class TimerService
{
    private readonly IBusyBarClient _client;

    public TimerService(IBusyBarClient client, TimerController controller)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        Controller = controller ?? throw new ArgumentNullException(nameof(controller));
    }

    public TimerController Controller { get; }

    /// <summary>Read back after each write. Disable when the state stream is used for confirmation instead.</summary>
    public bool VerifyByReadBack { get; init; } = true;

    public async Task<BusySnapshotDocument> RefreshAsync(CancellationToken ct = default)
    {
        var doc = await _client.Timer.GetSnapshotAsync(ct).ConfigureAwait(false);
        Controller.Observe(doc);
        return doc;
    }

    public async Task<TimerCommandResult> StartProfileAsync(ProfileSlot slot, CancellationToken ct = default)
    {
        var profile = await _client.Timer.GetProfileAsync(slot, ct).ConfigureAwait(false);
        await RefreshAsync(ct).ConfigureAwait(false);
        return await SendAsync(Controller.StartProfile(profile), ct).ConfigureAwait(false);
    }

    public async Task<TimerCommandResult> StartSimpleAsync(TimeSpan duration, string? cardId = null, BusyBarSettings? settings = null, CancellationToken ct = default)
    {
        await RefreshAsync(ct).ConfigureAwait(false);
        return await SendAsync(Controller.StartSimple(duration, cardId, settings), ct).ConfigureAwait(false);
    }

    public async Task<TimerCommandResult> StartIntervalAsync(TimerSettings interval, string? cardId = null, BusyBarSettings? settings = null, CancellationToken ct = default)
    {
        await RefreshAsync(ct).ConfigureAwait(false);
        return await SendAsync(Controller.StartInterval(interval, cardId, settings), ct).ConfigureAwait(false);
    }

    public async Task<TimerCommandResult> StartInfiniteAsync(string? cardId = null, BusyBarSettings? settings = null, CancellationToken ct = default)
    {
        await RefreshAsync(ct).ConfigureAwait(false);
        return await SendAsync(Controller.StartInfinite(cardId, settings), ct).ConfigureAwait(false);
    }

    public Task<TimerCommandResult> PauseAsync(CancellationToken ct = default) => RunAsync(Controller.Pause, ct);
    public Task<TimerCommandResult> ResumeAsync(CancellationToken ct = default) => RunAsync(Controller.Resume, ct);
    public Task<TimerCommandResult> TogglePauseAsync(CancellationToken ct = default) => RunAsync(Controller.TogglePause, ct);
    public Task<TimerCommandResult> SkipAsync(CancellationToken ct = default) => RunAsync(Controller.Skip, ct);
    public Task<TimerCommandResult> RestartPhaseAsync(TimeSpan? simpleTotal = null, CancellationToken ct = default) => RunAsync(c => Controller.RestartPhase(c, simpleTotal), ct);
    public Task<TimerCommandResult> AddTimeAsync(TimeSpan extra, CancellationToken ct = default) => RunAsync(c => Controller.AddTime(c, extra), ct);
    public Task<TimerCommandResult> StopAsync(CancellationToken ct = default) => RunAsync(c => Controller.Stop(c), ct);

    /// <summary>Writes a profile with a fresh timestamp and returns what the device stored.</summary>
    public async Task<BusyProfile> SaveProfileAsync(ProfileSlot slot, BusyProfile profile, CancellationToken ct = default)
    {
        var existing = await _client.Timer.GetProfileAsync(slot, ct).ConfigureAwait(false);
        Controller.ObserveProfile(slot, existing);
        var stamped = Controller.StampProfile(slot, profile);
        await _client.Timer.SetProfileAsync(slot, stamped, ct).ConfigureAwait(false);
        var stored = await _client.Timer.GetProfileAsync(slot, ct).ConfigureAwait(false);
        Controller.ObserveProfile(slot, stored);
        return stored;
    }

    public async Task<TimerCommandResult> SendAsync(BusySnapshotDocument doc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(doc);
        await _client.Timer.SetSnapshotAsync(doc, ct).ConfigureAwait(false);
        if (!VerifyByReadBack)
            return new TimerCommandResult(doc, null, false);
        var current = await RefreshAsync(ct).ConfigureAwait(false);
        var confirmed = current.SnapshotTimestampMs >= doc.SnapshotTimestampMs && current.Snapshot.Type == doc.Snapshot.Type;
        return new TimerCommandResult(doc, current, confirmed);
    }

    private async Task<TimerCommandResult> RunAsync(Func<BusySnapshotDocument, BusySnapshotDocument> build, CancellationToken ct)
    {
        var current = await RefreshAsync(ct).ConfigureAwait(false);
        return await SendAsync(build(current), ct).ConfigureAwait(false);
    }
}
