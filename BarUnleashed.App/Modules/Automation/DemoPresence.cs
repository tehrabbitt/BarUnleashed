// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation;
using BarUnleashed.Automation.Presence;

namespace BarUnleashed.App.Modules.Automation;

/// <summary>A pretend PC for screenshots: Teams is running and holds the microphone, a voice assistant is idle.</summary>
internal static class DemoPresence
{
    public static PresenceEnvironment Create() =>
        new(new Registry(), new Processes(), new Windows(), new Logs(), SystemClock.Instance, Supported: true);

    private sealed class Registry : IRegistryReader
    {
        private const string TeamsKey = MicrophoneConsentStore.MicrophoneKey + @"\MSTeams_demo";

        public IReadOnlyList<string> GetSubKeyNames(string path) =>
            path == MicrophoneConsentStore.MicrophoneKey ? ["MSTeams_demo", "NonPackaged"] : [];

        public long? GetInt64(string path, string valueName) => path == TeamsKey
            ? valueName == "LastUsedTimeStart" ? 133_000_000_000_000_000 : 0
            : null;
    }

    private sealed class Processes : IProcessLister
    {
        public IReadOnlyList<ProcessInfo> List() => [new(1001, "ms-teams"), new(1002, "explorer")];
    }

    private sealed class Windows : IWindowLister
    {
        public IReadOnlyList<WindowInfo> List() => [];
    }

    private sealed class Logs : ILogFileReader
    {
        public bool FolderExists(string folder) => false;
        public IReadOnlyList<LogFileInfo> List(string folder, string searchPattern) => [];
        public LogChunk Read(string path, long offset, int maxBytes) => new("", 0);
    }
}
