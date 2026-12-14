// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Presence;

/// <summary>An application that currently holds the microphone according to the Windows privacy consent store.</summary>
public sealed record MicrophoneUser(string KeyName, bool Packaged, string DisplayName, string? ExecutablePath)
{
    public string ExecutableName => ExecutablePath is null ? DisplayName : Path.GetFileNameWithoutExtension(ExecutablePath.Replace('\\', '/').Split('/')[^1]);

    public bool Matches(string nameFragment) =>
        DisplayName.Contains(nameFragment, StringComparison.OrdinalIgnoreCase) ||
        KeyName.Contains(nameFragment, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads HKCU\...\CapabilityAccessManager\ConsentStore\microphone. Windows writes LastUsedTimeStart when an app opens the
/// microphone and LastUsedTimeStop when it closes it; a start with a zero stop means "in use now". Desktop apps live under
/// NonPackaged with '#' in place of '\' in the executable path; Store apps use their package family name.
/// Approach also used by busylib-kmp (MIT), reimplemented here.
/// </summary>
public static class MicrophoneConsentStore
{
    public const string MicrophoneKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
    public const string NonPackagedKey = MicrophoneKey + @"\NonPackaged";

    public static IReadOnlyList<MicrophoneUser> ReadActiveUsers(IRegistryReader registry, IProcessLister? processes = null)
    {
        var users = new List<MicrophoneUser>();
        foreach (var name in registry.GetSubKeyNames(MicrophoneKey))
        {
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase)) continue;
            if (IsActive(registry, MicrophoneKey + "\\" + name))
                users.Add(new MicrophoneUser(name, true, name.Split('_')[0], null));
        }
        foreach (var name in registry.GetSubKeyNames(NonPackagedKey))
        {
            if (!IsActive(registry, NonPackagedKey + "\\" + name)) continue;
            var path = name.Replace('#', '\\');
            var file = path.Split('\\')[^1];
            users.Add(new MicrophoneUser(name, false, file, path));
        }
        if (processes is null || users.Count == 0) return users;

        var running = new HashSet<string>(processes.List().Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        return users.Where(u => u.Packaged || running.Contains(u.ExecutableName)).ToList();
    }

    private static bool IsActive(IRegistryReader registry, string key)
    {
        var start = registry.GetInt64(key, "LastUsedTimeStart");
        var stop = registry.GetInt64(key, "LastUsedTimeStop");
        return start is > 0 && stop == 0;
    }
}

/// <summary>InCall while any application not on the ignore list holds the microphone. Windows only.</summary>
public sealed class MicrophoneInUseSource : PollingPresenceSource
{
    public const string SourceName = "microphone";
    private readonly PresenceEnvironment _env;
    private readonly IReadOnlyList<string> _ignored;

    public MicrophoneInUseSource(PresenceEnvironment env, TimeSpan? interval = null, IEnumerable<string>? ignoredApps = null)
        : base(SourceName, interval ?? TimeSpan.FromSeconds(2))
    {
        _env = env;
        _ignored = (ignoredApps ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
    }

    public IReadOnlyList<MicrophoneUser> Users { get; private set; } = [];

    protected override PresenceReading Poll()
    {
        if (!_env.Supported)
        {
            LastError = "Microphone detection needs Windows.";
            return PresenceReading.Unknown(Name, LastError);
        }
        var users = MicrophoneConsentStore.ReadActiveUsers(_env.Registry, _env.Processes)
            .Where(u => !_ignored.Any(u.Matches))
            .ToList();
        Users = users;
        if (users.Count == 0) return new PresenceReading(PresenceState.Idle, Name);
        var first = users[0];
        var names = string.Join(", ", users.Select(u => u.DisplayName));
        return new PresenceReading(PresenceState.InCall, Name, $"Microphone in use by {names}", first.ExecutableName);
    }
}
