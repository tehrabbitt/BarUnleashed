// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;

namespace BarUnleashed.Simulator;

public static class StorageEndpoints
{
    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/storage/list", null, c => WithPath(c, (s, p) =>
        {
            var node = s.Storage.Find(p);
            if (node == null || !node.IsDir) return Reply.BadRequest();
            var list = new JsonArray();
            foreach (var child in node.Children.Values)
            {
                var o = new JsonObject { ["type"] = child.IsDir ? "dir" : "file", ["name"] = child.Name };
                if (!child.IsDir) o["size"] = child.Data.LongLength;
                list.Add(o);
            }
            return Reply.Json(new JsonObject { ["list"] = list });
        }));

        r.Map("GET", "/api/storage/read", null, c => WithPath(c, (s, p) =>
        {
            var node = s.Storage.Find(p);
            if (node == null || node.IsDir) return Reply.BadRequest();
            var reply = Reply.Raw(node.Data.ToArray(), "application/octet-stream");
            reply.Headers["Content-Disposition"] = $"attachment; filename=\"{node.Name}\"";
            return reply;
        }));

        r.Map("POST", "/api/storage/write", null, Write);

        r.Map("DELETE", "/api/storage/remove", null, c => WithPath(c, (s, p) =>
            p.TrimEnd('/') != "/ext" && s.Storage.Remove(p) ? Reply.Ok() : Reply.BadRequest()));

        r.Map("POST", "/api/storage/mkdir", null, c => WithPath(c, (s, p) =>
            s.Storage.MkDir(p) ? Reply.Ok() : Reply.BadRequest()));

        r.Map("POST", "/api/storage/rename", "11.0.0", c =>
        {
            string? p = c.Query("path"), np = c.Query("new_path");
            if (!StorageTree.IsValidPath(p) || !StorageTree.IsValidPath(np)) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s => s.Storage.Rename(p!, np!) ? Reply.Ok() : Reply.BadRequest());
        });

        r.Map("GET", "/api/storage/status", "0.3.0", c => SystemEndpoints.Locked(c, s => Reply.Json(new JsonObject
        {
            ["used_bytes"] = s.Storage.Used,
            ["free_bytes"] = s.Storage.Free,
            ["total_bytes"] = s.Storage.Capacity,
        })));
    }

    static Reply WithPath(ApiContext c, Func<DeviceState, string, Reply> f)
    {
        string? p = c.Query("path");
        if (!StorageTree.IsValidPath(p)) return Reply.BadRequest();
        lock (c.State.Sync) return f(c.State, p!);
    }

    static async Task<Reply> Write(ApiContext c)
    {
        string? p = c.Query("path");
        string? append = c.Query("append");
        if (!StorageTree.IsValidPath(p) || (append != null && append is not ("0" or "1"))) return Reply.Error(400, "Bad Request", close: true);
        var (data, err) = await c.ReadUploadAsync(c.Options.MaxStorageUploadBytes ?? long.MaxValue, TimeSpan.FromSeconds(3));
        if (err != null) return err;
        lock (c.State.Sync)
        {
            return c.State.Storage.Write(p!, data, append == "1") switch
            {
                StorageTree.WriteResult.Ok => Reply.Ok(close: true),
                StorageTree.WriteResult.NoSpace => Reply.Error(508, "Failed to write file: no space", close: true),
                _ => Reply.Error(400, "Bad Request", close: true),
            };
        }
    }
}
