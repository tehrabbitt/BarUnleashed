// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Presence;

/// <summary>Follows the newest file matching a pattern in a folder, handing complete new lines to the caller.</summary>
public sealed class LogTailer(ILogFileReader reader, string folder, string pattern, int initialScanBytes = 512 * 1024, int maxReadBytes = 1024 * 1024)
{
    private string? _path;
    private long _offset;
    private string _carry = "";

    public string Folder { get; } = folder;
    public string? CurrentFile => _path;

    /// <summary>Returns lines written since the last call. After a switch to a new file the first call also returns its recent tail.</summary>
    public IReadOnlyList<string> ReadNewLines(out bool switchedFile)
    {
        switchedFile = false;
        var newest = reader.List(Folder, pattern).OrderByDescending(f => f.LastWrite).ThenByDescending(f => f.Path, StringComparer.Ordinal).FirstOrDefault();
        if (newest is null)
        {
            _path = null;
            return [];
        }
        if (newest.Path != _path || newest.Length < _offset)
        {
            switchedFile = true;
            _path = newest.Path;
            _offset = Math.Max(0, newest.Length - initialScanBytes);
            _carry = "";
        }
        if (newest.Length - _offset > maxReadBytes)
        {
            _offset = newest.Length - initialScanBytes;
            _carry = "";
        }
        if (newest.Length <= _offset) return [];

        var chunk = reader.Read(_path, _offset, maxReadBytes);
        _offset += chunk.Bytes;
        var text = _carry + chunk.Text;
        var lastNl = text.LastIndexOf('\n');
        if (lastNl < 0)
        {
            _carry = text.Length > 64 * 1024 ? "" : text;
            return [];
        }
        _carry = text[(lastNl + 1)..];
        return text[..lastNl].Split('\n').Select(l => l.TrimEnd('\r')).ToList();
    }

    public void Reset()
    {
        _path = null;
        _offset = 0;
        _carry = "";
    }
}
