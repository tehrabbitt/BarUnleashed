// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public static class DisplayEndpoints
{
    static readonly Regex AssetFile = new("^[a-zA-Z0-9._/-]{1,64}$");
    static readonly Regex Digits = new("^[0-9]{1,3}$");

    public static void Register(ApiRouter r)
    {
        r.Map("GET", "/api/display/brightness", null, c => SystemEndpoints.Locked(c, s =>
            Reply.Json(new JsonObject { ["value"] = s.BrightnessAuto ? "auto" : s.Brightness.ToString() })));
        r.Map("POST", "/api/display/brightness", null, c =>
        {
            string? v = c.Query("value");
            if (v == null) return Reply.BadRequest();
            bool auto = v == "auto";
            int value = 0;
            if (!auto && (!Digits.IsMatch(v) || (value = int.Parse(v)) > 100)) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s =>
            {
                s.BrightnessAuto = auto;
                if (!auto) s.Brightness = value;
                s.Notify(StateKind.Brightness);
                return Reply.Ok();
            });
        });

        r.Map("GET", "/api/audio/volume", null, c => SystemEndpoints.Locked(c, s => Reply.Json(new JsonObject { ["volume"] = s.Volume })));
        r.Map("POST", "/api/audio/volume", null, c =>
        {
            string? v = c.Query("volume");
            string? silent = c.Query("silent");
            if (v == null || !Digits.IsMatch(v) || int.Parse(v) > 100) return Reply.BadRequest();
            if (silent != null && silent is not ("0" or "1")) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s =>
            {
                s.Volume = int.Parse(v);
                if (silent != "1") s.SoundEffectsPlayed++;
                s.Notify(StateKind.AudioVolume);
                return Reply.Ok();
            });
        });
        r.Map("POST", "/api/audio/play", null, PlayAudio);
        r.Map("DELETE", "/api/audio/play", null, c => SystemEndpoints.Locked(c, s =>
        {
            if (s.AudioPlaying == null) return Reply.Error(410, "No audio is playing", close: true);
            s.AudioPlaying = null;
            return Reply.Ok(close: true);
        }));

        r.Map("POST", "/api/input", null, c =>
        {
            string? key = c.Query("key");
            if (key == null || !DeviceState.InputKeys.Contains(key)) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s => { s.Input(key); return Reply.Ok(); });
        });

        r.Map("GET", "/api/screen", null, c =>
        {
            string? d = c.Query("display");
            if (d is not ("0" or "1")) return Reply.BadRequest("Wrong display");
            byte[] frame;
            lock (c.State.Sync) frame = d == "0" ? Renderer.RenderFront(c.State) : Renderer.RenderBack(c.State);
            return Reply.Raw(Encoding.ASCII.GetBytes(Convert.ToBase64String(frame)), "image/bmp");
        });

        r.Map("POST", "/api/assets/upload", null, UploadAsset);
        r.Map("DELETE", "/api/assets/upload", null, c =>
        {
            string? app = c.Query("application_name");
            if (app == null || app.Length > 63 || !DrawValidator.AppName.IsMatch(app)) return Reply.BadRequest();
            return SystemEndpoints.Locked(c, s =>
            {
                var path = $"/ext/user_assets/{app}";
                if (s.Storage.Find(path) != null && !s.Storage.Remove(path)) return Reply.Error(503, "File delete failed");
                return Reply.Ok();
            });
        });

        r.Map("POST", "/api/display/draw", null, Draw);
        r.Map("DELETE", "/api/display/draw", null, ClearDraw);
    }

    static async Task<Reply> PlayAudio(ApiContext c)
    {
        var body = await c.ReadJsonAsync();
        if (body is not JsonObject o) return Reply.BadRequest();
        string? app = Json.Str(o["application_name"]);
        if (string.IsNullOrEmpty(app)) return Reply.BadRequest("Missing application_name");
        if (app.Length > 63 || !DrawValidator.AppName.IsMatch(app)) return Reply.BadRequest();
        bool hasPath = o.ContainsKey("path"), hasStock = o.ContainsKey("stock_path");
        if (hasPath && hasStock) return Reply.BadRequest("Both path and stock_path are defined");
        if (!hasPath && !hasStock) return Reply.BadRequest("Missing path or stock_path");
        string? p = Json.Str(o[hasPath ? "path" : "stock_path"]);
        if (string.IsNullOrEmpty(p) || !AssetFile.IsMatch(p)) return Reply.BadRequest("Invalid path");
        if (!p.EndsWith(".snd", StringComparison.Ordinal)) return Reply.BadRequest("Wrong file name");
        string full = hasPath ? $"/ext/user_assets/{app}/{p.TrimStart('/')}" : $"/ext/apps_assets/shared/sounds/{p[(p.LastIndexOf('/') + 1)..]}";
        lock (c.State.Sync)
        {
            var node = c.State.Storage.Find(full);
            if (node == null || node.IsDir) return Reply.Error(404, "Failed to play audio");
            c.State.AudioPlaying = full;
            c.State.AudioUntilMs = c.State.NowMs + Math.Max(300, node.Data.LongLength * 1000 / 88200);
        }
        return Reply.Ok();
    }

    static async Task<Reply> UploadAsset(ApiContext c)
    {
        string? app = c.Query("application_name");
        string? file = c.Query("file");
        if (app == null || app.Length > 63 || !DrawValidator.AppName.IsMatch(app)) return Reply.Error(400, "Bad Request", close: true);
        if (file == null || !AssetFile.IsMatch(file) || file.Contains("..")) return Reply.Error(400, "Bad Request", close: true);
        long limit = c.Options.MaxStorageUploadBytes ?? long.MaxValue;
        var (data, err) = await c.ReadUploadAsync(limit, TimeSpan.FromSeconds(3));
        if (err != null) return err;
        lock (c.State.Sync)
        {
            var res = c.State.Storage.Write($"/ext/user_assets/{app}/{file.TrimStart('/')}", data, false);
            return res switch
            {
                StorageTree.WriteResult.Ok => Reply.Ok(close: true),
                StorageTree.WriteResult.NoSpace => Reply.Error(508, "Failed to write file: no space", close: true),
                _ => Reply.Error(400, "Bad Request", close: true),
            };
        }
    }

    static async Task<Reply> Draw(ApiContext c)
    {
        var body = await c.ReadJsonAsync();
        lock (c.State.Sync)
        {
            var s = c.State;
            string? err = DrawValidator.Parse(body, s.Storage, s.NowMs, out var req);
            if (err != null) return Reply.BadRequest(err);
            if (!CanDraw(s, req!.AppName, req.Priority)) return Reply.Error(409, "Not drawn due to low priority");
            s.Draw.Merge(req.AppName, req.Priority, req.Elements);
            if (req.LedColor != null) s.Draw.LastLedColor = req.LedColor;
            return Reply.Ok();
        }
    }

    static bool CanDraw(DeviceState s, string app, int priority)
    {
        if (s.Timer.IsActive) return false;
        if (priority < DrawState.SystemAppPriority) return false;
        if (!s.Draw.Active) return true;
        return s.Draw.AppName == app ? priority >= s.Draw.Priority : priority > s.Draw.Priority;
    }

    static async Task<Reply> ClearDraw(ApiContext c)
    {
        string? queryApp = c.Query("application_name");
        JsonObject? body = null;
        if (c.HasBody)
        {
            var node = await c.ReadJsonAsync();
            if (node is not JsonObject o) return Reply.BadRequest();
            body = o;
        }
        if (queryApp != null && body != null && body.ContainsKey("application_name")) return Reply.BadRequest();
        string? app = queryApp ?? (body != null ? Json.Str(body["application_name"]) : null);
        if (body != null && body.ContainsKey("application_name") && app == null) return Reply.BadRequest();
        List<string>? ids = null;
        if (body != null && body.ContainsKey("element_ids"))
        {
            if (body["element_ids"] is not JsonArray arr) return Reply.BadRequest();
            ids = [];
            foreach (var n in arr)
            {
                if (Json.Str(n) is not string id) return Reply.BadRequest();
                ids.Add(id);
            }
        }
        lock (c.State.Sync)
        {
            var d = c.State.Draw;
            if (!d.Active || (app != null && d.AppName != app))
                return Reply.BadRequest("this application_name is currently not displaying anything");
            if (ids == null)
            {
                d.Clear();
                return Reply.Ok();
            }
            if (ids.Any(id => !d.Elements.ContainsKey(id))) return Reply.BadRequest("one of element_ids is non-existent");
            foreach (var id in ids) d.Elements.Remove(id);
            if (d.Elements.Count == 0) d.Clear(); else d.Generation++;
            return Reply.Ok();
        }
    }
}
