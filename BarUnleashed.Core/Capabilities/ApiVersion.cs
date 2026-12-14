// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace BarUnleashed.Core.Capabilities;

/// <summary>Semantic API version (major.minor.patch) as reported by GET /api/version.</summary>
public readonly record struct ApiVersion(int Major, int Minor, int Patch) : IComparable<ApiVersion>
{
    public static ApiVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a MAJOR.MINOR.PATCH version.");

    /// <summary>Lenient: accepts "29", "29.1", "29.1.0", a leading "v" and trailing suffixes such as "-rc1".</summary>
    public static bool TryParse(string? text, out ApiVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().TrimStart('v', 'V');
        var end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] == '.')) end++;
        var parts = t[..end].Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 3) return false;
        var n = new int[3];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return false;
        version = new ApiVersion(n[0], n[1], n[2]);
        return true;
    }

    public int CompareTo(ApiVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(ApiVersion a, ApiVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(ApiVersion a, ApiVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(ApiVersion a, ApiVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(ApiVersion a, ApiVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}
