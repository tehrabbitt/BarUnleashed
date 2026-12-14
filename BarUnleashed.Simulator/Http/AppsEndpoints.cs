// SPDX-License-Identifier: GPL-3.0-or-later
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public static class AppsEndpoints
{
    static readonly Regex AppId = new("^[a-z0-9_-]+(\\.[a-z0-9_-]+){2,}$");
    const string NewerThan27 = "28.0.0";

    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/apps/list", null, c => SystemEndpoints.Locked(c, s =>
            Reply.Json(new JsonObject { ["apps"] = new JsonArray(s.Apps.Select(a => (JsonNode)a.ToJson()).ToArray()) }, close: true)));

        r.Map("POST", "/api/apps/stage", null, Stage);
        r.Map("POST", "/api/apps/install", null, c =>
        {
            if (!long.TryParse(c.Query("install_key"), out long key)) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s =>
            {
                if (!s.StagedApps.Remove(key, out var staged)) return Reply.BadRequest();
                if (s.RunningAppId == staged.Info.Id) return Reply.Error(409, "Application is running", "app_running");
                s.Storage.Remove($"/ext/user_assets/{staged.Info.Id}");
                foreach (var (path, bytes) in staged.Files)
                    if (s.Storage.Write($"/ext/user_assets/{staged.Info.Id}/{path}", bytes, false) == StorageTree.WriteResult.NoSpace)
                        return Reply.Error(508, "Storage error", "storage_error");
                s.Apps.RemoveAll(a => a.Id == staged.Info.Id);
                s.Apps.Add(staged.Info);
                return Reply.Ok();
            });
        });
        r.Map("POST", "/api/apps/launch", null, c => WithApp(c, (s, app) =>
        {
            if (SemVer.TryParse(app.ApiVersion, out var need) && need.Major > SemVer.Parse(s.ApiVersion).Major)
                return Reply.Error(409, "API version mismatch, please update firmware");
            if (s.Timer.IsActive) return Reply.Error(409, "not started due to low priority");
            s.RunningAppId = app.Id;
            s.Mode = "apps";
            return Reply.Ok();
        }));
        r.Map("POST", "/api/apps/quit", null, c => SystemEndpoints.Locked(c, s =>
        {
            if (s.RunningAppId == null) return Reply.Error(409, "application is not running");
            s.RunningAppId = null;
            return Reply.Ok();
        }));
        r.Map("DELETE", "/api/apps", null, c => WithApp(c, (s, app) =>
        {
            if (s.Queue.Any(q => q.AppId == app.Id)) return Reply.Error(409, "Operations Queued");
            if (s.RunningAppId == app.Id) s.RunningAppId = null;
            s.Apps.Remove(app);
            s.Storage.Remove($"/ext/user_assets/{app.Id}");
            return Reply.Ok();
        }));
        r.Map("GET", "/api/apps/settings", null, c => WithApp(c, (s, app) =>
            app.SettingsDefaults == null
                ? Reply.Error(404, "Application has no settings schema")
                : Reply.Json(new JsonObject { ["version"] = app.SettingsVersion, ["values"] = app.SettingsValues!.DeepClone() })));
        r.Map("PUT", "/api/apps/settings", null, async c =>
        {
            var body = await c.ReadJsonAsync();
            return WithApp(c, (s, app) =>
            {
                if (app.SettingsDefaults == null) return Reply.Error(404, "Application has no settings schema");
                if (body is not JsonObject o || !Json.TryLong(o["version"], out long ver) || o["values"] is not JsonObject values)
                    return Reply.BadRequest();
                if (ver != app.SettingsVersion) return Reply.BadRequest();
                foreach (var (k, v) in values)
                {
                    if (!app.SettingsDefaults.TryGetPropertyValue(k, out var def)) return Reply.BadRequest();
                    if (KindOf(def) != KindOf(v)) return Reply.BadRequest();
                }
                if (app.SettingsDefaults.Any(kv => !values.ContainsKey(kv.Key))) return Reply.BadRequest();
                app.SettingsValues = (JsonObject)values.DeepClone();
                return Reply.Ok();
            });
        });
        r.Map("DELETE", "/api/apps/settings", null, c => WithApp(c, (s, app) =>
        {
            if (app.SettingsDefaults == null) return Reply.Error(404, "Application has no settings schema");
            app.SettingsValues = (JsonObject)app.SettingsDefaults.DeepClone();
            return Reply.Ok();
        }));

        r.Map("GET", "/api/apps/running", NewerThan27, c => SystemEndpoints.Locked(c, s =>
            s.RunningAppId == null ? Reply.Error(404, "App is not running") : Reply.Json(new JsonObject { ["app_id"] = s.RunningAppId })));
        r.Map("GET", "/api/apps/queue", NewerThan27, c => SystemEndpoints.Locked(c, s =>
            Reply.Json(new JsonObject { ["result"] = new JsonArray(s.Queue.Select(q => (JsonNode)q.ToJson()).ToArray()) })));
        r.Map("POST", "/api/apps/queue", NewerThan27, QueueAdd);
        r.Map("POST", "/api/apps/queue/cancel", NewerThan27, async c =>
        {
            if (await c.ReadJsonAsync() is not JsonObject o) return Reply.BadRequest();
            bool all = Json.TryBool(o["all"], out bool a) && a;
            bool hasId = Json.TryLong(o["item_id"], out long id);
            if (!all && !hasId) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s =>
            {
                var targets = all ? s.Queue.ToList() : s.Queue.Where(q => q.ItemId == id).ToList();
                if (!all && targets.Count == 0) return Reply.Error(404, "Not Found");
                foreach (var t in targets) s.FinishQueueItem(t, BSBState.Apps.QueueError.Cancelled);
                return Reply.Ok(202);
            });
        });
    }

    static string KindOf(JsonNode? n) => n?.GetValueKind() switch
    {
        System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => "bool",
        null => "null",
        var k => k.ToString()!,
    };

    static Reply WithApp(ApiContext c, Func<DeviceState, AppEntry, Reply> f)
    {
        string? id = c.Query("app_id");
        if (string.IsNullOrEmpty(id)) return Reply.BadRequest();
        lock (c.State.Sync)
        {
            var app = c.State.Apps.FirstOrDefault(a => a.Id == id);
            return app == null ? Reply.Error(404, "Not Found") : f(c.State, app);
        }
    }

    static async Task<Reply> QueueAdd(ApiContext c)
    {
        if (await c.ReadJsonAsync() is not JsonObject o || o["operations"] is not JsonArray ops || ops.Count < 1 || ops.Count > 100)
            return Reply.BadRequest();
        var parsed = new List<(string appId, string type, string? version, JsonObject op)>();
        foreach (var n in ops)
        {
            if (n is not JsonObject item) return Reply.BadRequest();
            string? appId = Json.Str(item["app_id"]);
            if (appId == null || !AppId.IsMatch(appId) || item["operation"] is not JsonObject op) return Reply.BadRequest();
            string? type = Json.Str(op["type"]);
            string? version = op.ContainsKey("version") ? Json.Str(op["version"]) : null;
            if (op.ContainsKey("version") && (version == null || !SemVer.TryParse(version, out _))) return Reply.BadRequest();
            if (type == "install")
            {
                string? url = Json.Str(op["url"]);
                if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return Reply.BadRequest();
            }
            else if (type != "remove") return Reply.BadRequest();
            parsed.Add((appId, type, version, op));
        }
        lock (c.State.Sync)
        {
            var s = c.State;
            var result = new JsonArray();
            foreach (var (appId, type, version, op) in parsed)
            {
                var opJson = new JsonObject { ["type"] = type };
                if (version != null) opJson["version"] = version;
                var entry = new JsonObject { ["app_id"] = appId, ["operation"] = opJson };
                if (type == "remove" && s.Apps.All(a => a.Id != appId)) entry["error"] = "not_found";
                else if (s.Queue.Count >= 16) entry["error"] = "queue_full";
                else entry["item_id"] = s.EnqueueApp(appId, type, version).ItemId;
                result.Add(entry);
            }
            return Reply.Json(new JsonObject { ["result"] = result }, 202);
        }
    }

    static async Task<Reply> Stage(ApiContext c)
    {
        var (data, err) = await c.ReadUploadAsync(c.Options.MaxPackageBytes, TimeSpan.FromSeconds(5));
        if (err != null)
        {
            if (err.Status == 408) return Reply.Error(408, "Upload timeout", "timeout", close: true);
            return err;
        }
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            Stream stream = new MemoryStream(data!);
            if (data!.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B) stream = new GZipStream(stream, CompressionMode.Decompress);
            using var reader = new TarReader(stream);
            TarEntry? e;
            while ((e = reader.GetNextEntry()) != null)
            {
                if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || e.DataStream == null) continue;
                using var ms = new MemoryStream();
                e.DataStream.CopyTo(ms);
                files[e.Name.Replace('\\', '/').TrimStart('.', '/')] = ms.ToArray();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or EndOfStreamException or IOException or ArgumentException)
        {
            return Reply.Error(400, "Failed to unpack application package", "unpack_error", close: true);
        }
        if (files.Count == 0) return Reply.Error(400, "Failed to unpack application package", "unpack_error", close: true);

        var manifestKey = files.Keys.FirstOrDefault(k => k == "appmeta/manifest.json" || Regex.IsMatch(k, "^[^/]+/appmeta/manifest\\.json$"));
        var manifest = manifestKey == null ? null : Json.TryParse(files[manifestKey]) as JsonObject;
        string? id = manifest == null ? null : Json.Str(manifest["id"]);
        string? name = manifest == null ? null : Json.Str(manifest["name"]);
        string? version = manifest == null ? null : Json.Str(manifest["version"]);
        string? api = manifest == null ? null : Json.Str(manifest["api_version"]);
        if (manifest == null || !Json.TryLong(manifest["format_version"], out long fmt) || fmt != 1 || id == null || !AppId.IsMatch(id)
            || string.IsNullOrEmpty(name) || !SemVer.TryParse(version, out _) || !SemVer.TryParse(api, out var apiVer)
            || files.Keys.All(k => !k.EndsWith("scripts/main.js")))
            return Reply.Error(400, "Invalid or missing application manifest", "manifest_error", close: true);

        string prefix = manifestKey!.Length > "appmeta/manifest.json".Length ? manifestKey[..^"appmeta/manifest.json".Length] : "";
        var appFiles = files.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key[prefix.Length..], kv => kv.Value);
        if (appFiles.Keys.Any(k => !StorageTree.IsValidPath("/ext/user_assets/x.y.z/" + k)))
            return Reply.Error(400, "Invalid file name in package", "unpack_error", close: true);

        var info = new AppEntry
        {
            Id = id,
            Name = name!,
            Version = version!,
            ApiVersion = api!,
            Author = Json.Str(manifest["author"]) ?? "",
            Description = Json.Str(manifest["description"]) ?? "",
            IsDebug = Json.TryBool(manifest["debug"], out bool dbg) && dbg,
        };
        if (appFiles.TryGetValue("appmeta/icon_front_8x8.png", out _)) info.IconPath = $"/ext/user_assets/{id}/appmeta/icon_front_8x8.png";
        if (appFiles.TryGetValue("appmeta/settings.json", out var schemaBytes) && Json.TryParse(schemaBytes) is JsonObject schema)
        {
            var defaults = new JsonObject();
            if (schema["fields"] is JsonArray fields)
                foreach (var f in fields.OfType<JsonObject>())
                    if (Json.Str(f["id"]) is string fid && f["default"] is JsonNode def) defaults[fid] = def.DeepClone();
            info.SettingsVersion = Json.TryLong(schema["version"], out long sv) ? (int)sv : 1;
            info.SettingsDefaults = defaults;
            info.SettingsValues = (JsonObject)defaults.DeepClone();
        }

        lock (c.State.Sync)
        {
            var s = c.State;
            if (apiVer.Major > SemVer.Parse(s.ApiVersion).Major)
                return Reply.Error(400, "Application requires a newer API version", "api_mismatch", close: true);
            long key;
            do key = RandomNumberGenerator.GetInt32(1, int.MaxValue); while (s.StagedApps.ContainsKey(key));
            s.StagedApps[key] = new StagedApp { Info = info, Files = appFiles };
            var result = new JsonObject { ["result"] = "OK", ["install_key"] = key, ["staged"] = info.ToJson() };
            var installed = s.Apps.FirstOrDefault(a => a.Id == id);
            if (installed != null) result["installed"] = installed.ToJson();
            return Reply.Json(result, close: true);
        }
    }
}
