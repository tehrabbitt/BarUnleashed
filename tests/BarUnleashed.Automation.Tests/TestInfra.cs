// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Reflection;
using BarUnleashed.Automation;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Tests;

public sealed class ManualClock(DateTimeOffset? start = null) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = start ?? new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    public void Advance(TimeSpan by) => UtcNow += by;
}

/// <summary>In-memory IBusyBarClient: records draws and mimics the device's draw refusal during a timer session.</summary>
public sealed class FakeBar : IBusyBarClient
{
    public readonly List<DrawRequest> Draws = [];
    public readonly List<(string? App, IReadOnlyList<string>? Ids)> Clears = [];
    public readonly List<(string App, string File, byte[] Data)> Uploads = [];
    public readonly List<PlayAudioRequest> Plays = [];
    public bool TimerActive { get; set; }
    public bool Offline { get; set; }
    public Func<DrawRequest, Exception?>? DrawFault { get; set; }
    public int SnapshotReads { get; private set; }

    public FakeBar()
    {
        Assets = new AssetsImpl(this);
        Audio = new AudioImpl(this);
        Timer = new TimerImpl(this);
        System = Unused<ISystemApi>();
        Access = Unused<IAccessApi>();
        Name = Unused<INameApi>();
        Time = Unused<ITimeApi>();
        Display = Unused<IDisplayApi>();
        Screen = Unused<IScreenApi>();
        Input = Unused<IInputApi>();
        Wifi = Unused<IWifiApi>();
        Ble = Unused<IBleApi>();
        SmartHome = Unused<ISmartHomeApi>();
        Storage = Unused<IStorageApi>();
        Update = Unused<IUpdateApi>();
        Account = Unused<IAccountApi>();
        Apps = Unused<IAppsApi>();
    }

    public DrawRequest? LastDraw => Draws.Count == 0 ? null : Draws[^1];

    public Uri BaseUri { get; } = new("http://192.0.2.10/");
    public string? ApiToken { get; set; }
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

    private static T Unused<T>() where T : class => DispatchProxy.Create<T, ThrowingProxy>();

    public class ThrowingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException($"FakeBar does not implement {targetMethod?.Name}.");
    }

    private void ThrowIfOffline(string path)
    {
        if (Offline) throw new BusyBarConnectionException("POST", path, new HttpRequestException("offline"));
    }

    private sealed class AssetsImpl(FakeBar bar) : IAssetsApi
    {
        public Task UploadAsync(string applicationName, string file, Stream content, long length, IProgress<long>? progress = null, CancellationToken ct = default)
        {
            bar.ThrowIfOffline("/api/assets/upload");
            var ms = new MemoryStream();
            content.CopyTo(ms);
            bar.Uploads.Add((applicationName, file, ms.ToArray()));
            return Task.CompletedTask;
        }

        public Task DeleteAllAsync(string applicationName, CancellationToken ct = default) => Task.CompletedTask;

        public Task DrawAsync(DrawRequest request, CancellationToken ct = default)
        {
            bar.ThrowIfOffline("/api/display/draw");
            if (bar.TimerActive) throw new BusyBarApiException(HttpStatusCode.Conflict, "Not drawn due to low priority", null, "POST", "/api/display/draw");
            if (bar.DrawFault?.Invoke(request) is { } ex) throw ex;
            var errors = request.Validate();
            if (errors.Count > 0) throw new BusyBarApiException(HttpStatusCode.BadRequest, errors[0], null, "POST", "/api/display/draw");
            bar.Draws.Add(request);
            return Task.CompletedTask;
        }

        public Task ClearDrawAsync(string? applicationName = null, IReadOnlyList<string>? elementIds = null, CancellationToken ct = default)
        {
            bar.ThrowIfOffline("/api/display/draw");
            bar.Clears.Add((applicationName, elementIds));
            return Task.CompletedTask;
        }
    }

    private sealed class AudioImpl(FakeBar bar) : IAudioApi
    {
        public Task<int> GetVolumeAsync(CancellationToken ct = default) => Task.FromResult(50);
        public Task SetVolumeAsync(int volume, bool silent = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task PlayAsync(PlayAudioRequest request, CancellationToken ct = default)
        {
            bar.Plays.Add(request);
            return Task.CompletedTask;
        }
        public Task<bool> StopAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class TimerImpl(FakeBar bar) : ITimerApi
    {
        public Task<BusySnapshotDocument> GetSnapshotAsync(CancellationToken ct = default)
        {
            bar.ThrowIfOffline("/api/busy/snapshot");
            bar.SnapshotReads++;
            var snap = bar.TimerActive
                ? new TimerSnapshot { Type = TimerType.Simple, IsPaused = false, TimeLeftMs = 600_000, CardId = "00000000-0000-0000-0000-000000000001" }
                : TimerSnapshot.NotStarted;
            return Task.FromResult(new BusySnapshotDocument { Snapshot = snap, SnapshotTimestampMs = 1 });
        }

        public Task SetSnapshotAsync(BusySnapshotDocument snapshot, CancellationToken ct = default) => Task.CompletedTask;
        public Task<BusyProfile> GetProfileAsync(ProfileSlot slot, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetProfileAsync(ProfileSlot slot, BusyProfile profile, CancellationToken ct = default) => throw new NotSupportedException();
    }
}

public sealed class FakeRegistry : IRegistryReader
{
    private readonly Dictionary<string, Dictionary<string, long>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public void SetMic(string subKey, long start, long stop, bool packaged)
    {
        var path = (packaged ? MicrophoneConsentStore.MicrophoneKey : MicrophoneConsentStore.NonPackagedKey) + "\\" + subKey;
        _keys[path] = new(StringComparer.OrdinalIgnoreCase) { ["LastUsedTimeStart"] = start, ["LastUsedTimeStop"] = stop };
    }

    public void Clear() => _keys.Clear();

    public IReadOnlyList<string> GetSubKeyNames(string path)
    {
        var prefix = path + "\\";
        var names = _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..].Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (path.Equals(MicrophoneConsentStore.MicrophoneKey, StringComparison.OrdinalIgnoreCase) &&
            _keys.Keys.Any(k => k.StartsWith(MicrophoneConsentStore.NonPackagedKey, StringComparison.OrdinalIgnoreCase)) &&
            !names.Contains("NonPackaged"))
            names.Add("NonPackaged");
        return names;
    }

    public long? GetInt64(string path, string valueName) =>
        _keys.TryGetValue(path, out var v) && v.TryGetValue(valueName, out var x) ? x : null;
}

public sealed class FakeProcesses : IProcessLister
{
    public List<ProcessInfo> Items { get; } = [];
    public FakeProcesses Add(string name, int id = 0)
    {
        Items.Add(new ProcessInfo(id == 0 ? 1000 + Items.Count : id, name));
        return this;
    }
    public IReadOnlyList<ProcessInfo> List() => Items.ToList();
}

public sealed class FakeWindows : IWindowLister
{
    public List<WindowInfo> Items { get; } = [];
    public IReadOnlyList<WindowInfo> List() => Items.ToList();
}

public sealed class FakeLogs : ILogFileReader
{
    public Dictionary<string, (string Content, DateTimeOffset Written)> Files { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Folders { get; } = new(StringComparer.Ordinal);

    public void Append(string path, string text, DateTimeOffset at)
    {
        Folders.Add(Path.GetDirectoryName(path)!.Replace('\\', '/'));
        Files[path] = Files.TryGetValue(path, out var f) ? (f.Content + text, at) : (text, at);
    }

    public bool FolderExists(string folder) => Folders.Contains(folder.Replace('\\', '/'));

    public IReadOnlyList<LogFileInfo> List(string folder, string searchPattern)
    {
        var prefix = searchPattern.Split('*')[0];
        var suffix = searchPattern.Split('*')[^1];
        return Files.Where(kv => Path.GetDirectoryName(kv.Key)!.Replace('\\', '/') == folder.Replace('\\', '/'))
            .Where(kv => Path.GetFileName(kv.Key).StartsWith(prefix, StringComparison.Ordinal) && kv.Key.EndsWith(suffix, StringComparison.Ordinal))
            .Select(kv => new LogFileInfo(kv.Key, System.Text.Encoding.UTF8.GetByteCount(kv.Value.Content), kv.Value.Written))
            .ToList();
    }

    public LogChunk Read(string path, long offset, int maxBytes)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(Files[path].Content);
        if (offset >= bytes.Length) return new LogChunk("", 0);
        var n = (int)Math.Min(maxBytes, bytes.Length - offset);
        return new LogChunk(System.Text.Encoding.UTF8.GetString(bytes, (int)offset, n), n);
    }
}

public sealed class FakeSource(string name) : IPresenceSource
{
    public string Name { get; } = name;
    public PresenceReading Current { get; private set; } = PresenceReading.Unknown(name);
    public event EventHandler<PresenceReading>? Changed;
    public string? LastError => null;
    public void Start() { }
    public void Stop() { }
    public void Dispose() { }

    public void Set(PresenceState state, string? detail = null)
    {
        Current = new PresenceReading(state, Name, detail);
        Changed?.Invoke(this, Current);
    }
}

public static class Env
{
    public static (PresenceEnvironment Env, FakeRegistry Reg, FakeProcesses Procs, FakeWindows Wins, FakeLogs Logs, ManualClock Clock) Create()
    {
        var reg = new FakeRegistry();
        var procs = new FakeProcesses();
        var wins = new FakeWindows();
        var logs = new FakeLogs();
        var clock = new ManualClock();
        return (new PresenceEnvironment(reg, procs, wins, logs, clock), reg, procs, wins, logs, clock);
    }
}
