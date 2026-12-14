// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public sealed class StorageNode
{
    public required string Name { get; init; }
    public bool IsDir { get; init; }
    public byte[] Data { get; set; } = [];
    public SortedDictionary<string, StorageNode> Children { get; } = new(StringComparer.Ordinal);

    public long TotalSize => IsDir ? Children.Values.Sum(c => c.TotalSize) : Data.LongLength;
}

/// <summary>In-memory file tree rooted at /ext. Not thread safe; callers hold DeviceState.Sync.</summary>
public sealed class StorageTree
{
    static readonly Regex SanePath = new("^/ext(/[A-Za-z0-9._-]+)*/?$");

    public StorageNode Root { get; } = new() { Name = "ext", IsDir = true };
    public long Capacity { get; set; }

    public StorageTree(long capacity) => Capacity = capacity;

    public long Used => Root.TotalSize;
    public long Free => Math.Max(0, Capacity - Used);

    public static bool IsValidPath(string? path) =>
        path != null && path.Length <= 255 && SanePath.IsMatch(path) && !path.Contains("..");

    static string[] Split(string path) =>
        path.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();

    public StorageNode? Find(string path)
    {
        if (!IsValidPath(path)) return null;
        var node = Root;
        foreach (var part in Split(path))
        {
            if (!node.IsDir || !node.Children.TryGetValue(part, out var child)) return null;
            node = child;
        }
        return node;
    }

    StorageNode? Parent(string path, bool create, out string leaf)
    {
        var parts = Split(path);
        leaf = parts.Length > 0 ? parts[^1] : "";
        if (parts.Length == 0) return null;
        var node = Root;
        foreach (var part in parts[..^1])
        {
            if (!node.Children.TryGetValue(part, out var child))
            {
                if (!create) return null;
                child = new StorageNode { Name = part, IsDir = true };
                node.Children[part] = child;
            }
            if (!child.IsDir) return null;
            node = child;
        }
        return node;
    }

    public bool MkDir(string path, bool parents = false)
    {
        if (!IsValidPath(path)) return false;
        var parent = Parent(path, parents, out var leaf);
        if (parent == null) return false;
        if (parent.Children.TryGetValue(leaf, out var existing)) return parents && existing.IsDir;
        parent.Children[leaf] = new StorageNode { Name = leaf, IsDir = true };
        return true;
    }

    public enum WriteResult { Ok, BadPath, NoSpace }

    public WriteResult Write(string path, ReadOnlySpan<byte> data, bool append)
    {
        if (!IsValidPath(path) || path.EndsWith('/')) return WriteResult.BadPath;
        var parent = Parent(path, true, out var leaf);
        if (parent == null) return WriteResult.BadPath;
        parent.Children.TryGetValue(leaf, out var node);
        if (node is { IsDir: true }) return WriteResult.BadPath;
        long oldSize = node?.Data.LongLength ?? 0;
        long newSize = append ? oldSize + data.Length : data.Length;
        if (Used - oldSize + newSize > Capacity) return WriteResult.NoSpace;
        if (node == null)
        {
            node = new StorageNode { Name = leaf };
            parent.Children[leaf] = node;
        }
        if (append)
        {
            var buf = new byte[newSize];
            node.Data.CopyTo(buf, 0);
            data.CopyTo(buf.AsSpan((int)oldSize));
            node.Data = buf;
        }
        else
        {
            node.Data = data.ToArray();
        }
        return WriteResult.Ok;
    }

    public void WriteText(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text), false);

    public bool Remove(string path)
    {
        if (!IsValidPath(path)) return false;
        var parent = Parent(path, false, out var leaf);
        if (parent == null) return false;
        return parent.Children.Remove(leaf);
    }

    public bool Rename(string from, string to)
    {
        if (!IsValidPath(from) || !IsValidPath(to)) return false;
        if (to.TrimEnd('/').StartsWith(from.TrimEnd('/') + "/", StringComparison.Ordinal)) return false;
        var srcParent = Parent(from, false, out var srcLeaf);
        if (srcParent == null || !srcParent.Children.TryGetValue(srcLeaf, out var node)) return false;
        var dstParent = Parent(to, false, out var dstLeaf);
        if (dstParent == null || dstParent.Children.ContainsKey(dstLeaf)) return false;
        srcParent.Children.Remove(srcLeaf);
        var moved = new StorageNode { Name = dstLeaf, IsDir = node.IsDir, Data = node.Data };
        foreach (var kv in node.Children) moved.Children[kv.Key] = kv.Value;
        dstParent.Children[dstLeaf] = moved;
        return true;
    }
}
