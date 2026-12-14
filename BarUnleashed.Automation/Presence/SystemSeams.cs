// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace BarUnleashed.Automation.Presence;

/// <summary>Read only access to HKEY_CURRENT_USER.</summary>
public interface IRegistryReader
{
    IReadOnlyList<string> GetSubKeyNames(string path);
    long? GetInt64(string path, string valueName);
}

public sealed record ProcessInfo(int Id, string Name);

public interface IProcessLister
{
    /// <summary>Running processes; <see cref="ProcessInfo.Name"/> is the executable name without ".exe".</summary>
    IReadOnlyList<ProcessInfo> List();
}

public sealed record WindowInfo(int ProcessId, string ClassName, string Title);

public interface IWindowLister
{
    /// <summary>Visible top level windows.</summary>
    IReadOnlyList<WindowInfo> List();
}

public sealed record LogFileInfo(string Path, long Length, DateTimeOffset LastWrite);

public sealed record LogChunk(string Text, int Bytes);

/// <summary>Reads the tail of growing log files shared with the writing process.</summary>
public interface ILogFileReader
{
    bool FolderExists(string folder);
    IReadOnlyList<LogFileInfo> List(string folder, string searchPattern);
    /// <summary>Reads at most <paramref name="maxBytes"/> starting at <paramref name="offset"/>.</summary>
    LogChunk Read(string path, long offset, int maxBytes);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryReader : IRegistryReader
{
    public IReadOnlyList<string> GetSubKeyNames(string path)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }

    public long? GetInt64(string path, string valueName)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, writable: false);
        return key?.GetValue(valueName) switch
        {
            long l => l,
            int i => i,
            string s when long.TryParse(s, out var p) => p,
            _ => null,
        };
    }
}

public sealed class SystemProcessLister : IProcessLister
{
    public IReadOnlyList<ProcessInfo> List()
    {
        var list = new List<ProcessInfo>();
        foreach (var p in Process.GetProcesses())
        {
            try { list.Add(new ProcessInfo(p.Id, p.ProcessName)); }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        return list;
    }
}

[SupportedOSPlatform("windows")]
public sealed partial class Win32WindowLister : IWindowLister
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    public IReadOnlyList<WindowInfo> List()
    {
        var list = new List<WindowInfo>();
        var title = new StringBuilder(256);
        var cls = new StringBuilder(256);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            title.Clear();
            cls.Clear();
            GetWindowTextW(h, title, title.Capacity);
            GetClassNameW(h, cls, cls.Capacity);
            GetWindowThreadProcessId(h, out var pid);
            list.Add(new WindowInfo((int)pid, cls.ToString(), title.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }
}

public sealed class FileSystemLogReader : ILogFileReader
{
    public bool FolderExists(string folder) => Directory.Exists(folder);

    public IReadOnlyList<LogFileInfo> List(string folder, string searchPattern)
    {
        if (!Directory.Exists(folder)) return [];
        return new DirectoryInfo(folder).EnumerateFiles(searchPattern)
            .Select(f => new LogFileInfo(f.FullName, f.Length, f.LastWriteTimeUtc))
            .ToList();
    }

    public LogChunk Read(string path, long offset, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (offset >= fs.Length) return new LogChunk("", 0);
        fs.Seek(offset, SeekOrigin.Begin);
        var buf = new byte[(int)Math.Min(maxBytes, fs.Length - offset)];
        var n = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        return new LogChunk(Encoding.UTF8.GetString(buf, 0, n), n);
    }
}

/// <summary>Seams for one machine. On non-Windows the registry and window seams are empty.</summary>
public sealed record PresenceEnvironment(IRegistryReader Registry, IProcessLister Processes, IWindowLister Windows, ILogFileReader Logs, IClock Clock,
    bool Supported = true)
{
    public static PresenceEnvironment Default()
    {
        if (OperatingSystem.IsWindows())
            return new(new WindowsRegistryReader(), new SystemProcessLister(), new Win32WindowLister(), new FileSystemLogReader(), SystemClock.Instance);
        return new(new EmptyRegistry(), new SystemProcessLister(), new EmptyWindows(), new FileSystemLogReader(), SystemClock.Instance, Supported: false);
    }

    private sealed class EmptyRegistry : IRegistryReader
    {
        public IReadOnlyList<string> GetSubKeyNames(string path) => [];
        public long? GetInt64(string path, string valueName) => null;
    }

    private sealed class EmptyWindows : IWindowLister
    {
        public IReadOnlyList<WindowInfo> List() => [];
    }
}
