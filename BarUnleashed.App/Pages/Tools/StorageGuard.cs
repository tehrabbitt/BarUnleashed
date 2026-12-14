// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;

namespace BarUnleashed.App.Pages.Tools;

/// <summary>Path rules for the file manager: everything under /ext is browsable, only the user area is writable unless unlocked.</summary>
public static class StorageGuard
{
    public static bool CanModify(string path, bool unlocked) =>
        StoragePaths.IsValid(path) && path.TrimEnd('/') != StoragePaths.Root
        && (unlocked || (StoragePaths.IsUserWritable(path) && path.TrimEnd('/') != StoragePaths.UserAssets));

    /// <summary>True when entries may be created inside <paramref name="directory"/>.</summary>
    public static bool CanCreateIn(string directory, bool unlocked) =>
        StoragePaths.IsValid(directory) && (unlocked || StoragePaths.IsUserWritable(directory));

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.Length <= 128
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    /// <summary>Joins a directory and a name, or null when the result is not a valid device path.</summary>
    public static string? Combine(string directory, string name)
    {
        if (!IsValidName(name)) return null;
        var path = directory.TrimEnd('/') + "/" + name;
        return StoragePaths.IsValid(path) ? path : null;
    }

    public static string Parent(string path)
    {
        var p = path.TrimEnd('/');
        if (p == StoragePaths.Root || !p.StartsWith(StoragePaths.Root + "/", StringComparison.Ordinal)) return StoragePaths.Root;
        var i = p.LastIndexOf('/');
        return i <= StoragePaths.Root.Length ? StoragePaths.Root : p[..i];
    }

    /// <summary>Breadcrumb parts from /ext down to <paramref name="path"/>: (label, full path).</summary>
    public static IReadOnlyList<(string Name, string Path)> Segments(string path)
    {
        var list = new List<(string, string)> { ("ext", StoragePaths.Root) };
        var p = path.TrimEnd('/');
        if (!p.StartsWith(StoragePaths.Root + "/", StringComparison.Ordinal)) return list;
        var acc = StoragePaths.Root;
        foreach (var part in p[(StoragePaths.Root.Length + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            acc += "/" + part;
            list.Add((part, acc));
        }
        return list;
    }

    /// <summary>Makes a local file name safe for the device (letters, digits, dot, underscore, minus).</summary>
    public static string SanitizeName(string name)
    {
        var chars = name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_').ToArray();
        var s = new string(chars).Trim('.');
        if (s.Length > 128) s = s[..128];
        return s.Length == 0 ? "file" : s;
    }
}
