// SPDX-License-Identifier: GPL-3.0-or-later
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using BarUnleashed.Core.Draw;
using BarUnleashed.Simulator;

namespace BarUnleashed.App.Pages.Apps;

/// <summary>--demo states for screenshots of the Apps page (simulator only).</summary>
internal static class AppsDemo
{
    public const string DemoId = "sim.demo.weather";
    private static bool _seeded;

    public static bool IsAppsDemo(string? demo) => demo is not null && demo.StartsWith("apps", StringComparison.Ordinal);

    public const string Schema = """
        {
          "format_version": 1,
          "version": 1,
          "fields": {
            "units": { "label": "Units", "type": "enum", "default": "metric",
                       "options": [ { "value": "metric", "label": "Metric" }, { "value": "imperial", "label": "Imperial" } ] },
            "refresh": { "label": "Refresh every", "description": "Minutes between updates", "type": "integer", "default": 15, "min": 5, "max": 120, "step": 5 },
            "show_feels_like": { "label": "Show feels like", "type": "boolean", "default": true },
            "title": { "label": "Title", "type": "string", "default": "Weather", "min_length": 1, "max_length": 16 },
            "accent": { "label": "Accent colour", "type": "color", "default": "#FF5C16" },
            "quiet_from": { "label": "Quiet from", "description": "No updates at night", "type": "time", "default": "22:00" },
            "location": { "label": "Location", "type": "geolocation", "default": { "mode": "fixed", "name": "Berlin", "lat": 52.52, "lon": 13.405 } },
            "advanced": { "label": "Advanced", "description": "Fine tuning", "type": "group", "fields": {
                "api_key": { "label": "API key", "type": "string", "default": "", "sensitive": true, "max_length": 32 },
                "precision": { "label": "Decimals", "type": "integer", "default": 0, "min": 0, "max": 2 } } }
          }
        }
        """;

    public static void Seed(string? demo)
    {
        if (_seeded || Program.Simulator is not { } host) return;
        _seeded = true;
        var s = host.State;
        lock (s.Sync)
        {
            if (demo == "apps-empty")
            {
                foreach (var a in s.Apps) s.Storage.Remove($"/ext/user_assets/{a.Id}");
                s.Apps.Clear();
                return;
            }
            var form = SettingsForm.Parse(Schema);
            var defaults = form.ToValues();
            var app = new AppEntry
            {
                Id = DemoId,
                Name = "Weather Glance",
                Version = "1.4.0",
                ApiVersion = "27.12.0",
                Author = "Example Labs",
                Description = "Current temperature and the next hours on the front display, with a quiet window for the night.",
                IconPath = $"/ext/user_assets/{DemoId}/appmeta/icon_front_8x8.png",
                SettingsVersion = 1,
                SettingsDefaults = defaults,
                SettingsValues = (JsonObject)defaults.DeepClone(),
            };
            s.Apps.Add(app);
            s.Storage.WriteText($"/ext/user_assets/{DemoId}/appmeta/manifest.json",
                $$"""{"format_version":1,"id":"{{DemoId}}","name":"{{app.Name}}","version":"{{app.Version}}","api_version":"{{app.ApiVersion}}"}""");
            s.Storage.WriteText($"/ext/user_assets/{DemoId}/appmeta/settings.json", Schema);
            s.Storage.Write(app.IconPath, Icon(255, 176, 0), false);
            s.Storage.WriteText($"/ext/user_assets/{DemoId}/scripts/main.js", "// demo\n");
            s.Storage.Write("/ext/user_assets/sim.example.clock/appmeta/icon_front_8x8.png", Icon(0, 172, 52), false);
            foreach (var a in s.Apps.Where(a => a.Id == "sim.example.clock")) a.IconPath = "/ext/user_assets/sim.example.clock/appmeta/icon_front_8x8.png";
            if (demo is "apps-running" or "apps-restart") s.RunningAppId = DemoId;
        }
    }

    public static byte[] Icon(byte r, byte g, byte b)
    {
        var px = new PixelBuffer(8, 8);
        string[] art = ["..####..", ".#....#.", "#.#..#.#", "#......#", "#.#..#.#", "#..##..#", ".#....#.", "..####.."];
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                if (art[y][x] == '#') px.SetPixel(x, y, r, g, b);
        return PngEncoder.Encode(px);
    }

    public static byte[] Package(string id, string name, string version, bool withManifest = true)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gz, TarEntryFormat.Ustar, leaveOpen: true))
        {
            void Add(string path, byte[] data)
            {
                var e = new UstarTarEntry(TarEntryType.RegularFile, $"{id}/{path}") { DataStream = new MemoryStream(data) };
                tar.WriteEntry(e);
            }
            if (withManifest)
                Add("appmeta/manifest.json", Encoding.UTF8.GetBytes(
                    $$"""{"format_version":1,"id":"{{id}}","name":"{{name}}","version":"{{version}}","api_version":"27.12.0","author":"Example Labs","description":"Shows a short message from your desk on the front display."}"""));
            Add("appmeta/icon_front_8x8.png", Icon(30, 144, 255));
            Add("scripts/main.js", Encoding.UTF8.GetBytes("// demo\n"));
        }
        return ms.ToArray();
    }

    public static async Task RunAsync(AppsPageViewModel vm, string demo, CancellationToken ct)
    {
        if (!IsAppsDemo(demo) || !vm.Session.IsConnected) return;
        AppTileViewModel? Demo() => vm.Apps.FirstOrDefault(a => a.Id == DemoId);
        switch (demo)
        {
            case "apps-detail" or "apps-running" or "apps-restart" or "apps-delete" or "apps-invalid":
                if (Demo() is { } tile) await vm.OpenCommand.ExecuteAsync(tile);
                if (vm.Detail is { Form: { } form } d)
                {
                    if (demo is "apps-restart" or "apps-invalid")
                    {
                        var title = form.All.OfType<StringField>().First(f => f.Key == "title");
                        var refresh = form.All.OfType<IntegerField>().First(f => f.Key == "refresh");
                        if (demo == "apps-invalid")
                        {
                            title.Value = "";
                            refresh.Text = "300";
                            form.All.OfType<ColorField>().First().Text = "#FF5C1";
                        }
                        else
                        {
                            title.Value = "Outside";
                            await d.SaveCommand.ExecuteAsync(null);
                        }
                    }
                    if (demo == "apps-delete") _ = d.DeleteCommand.ExecuteAsync(null);
                }
                break;
            case "apps-clock":
                if (vm.Apps.FirstOrDefault(a => a.Id == "sim.example.clock") is { } clock) await vm.OpenCommand.ExecuteAsync(clock);
                break;
            case "apps-install":
                _ = vm.InstallBytesAsync("desk-note-1.0.0.tgz", Package("sim.demo.note", "Desk Note", "1.0.0"));
                break;
            case "apps-update":
                _ = vm.InstallBytesAsync("weather-glance-1.5.0.tgz", Package(DemoId, "Weather Glance", "1.5.0"));
                break;
            case "apps-failed":
                _ = vm.InstallBytesAsync("broken.tgz", Package("sim.demo.broken", "Broken", "1.0.0", withManifest: false));
                break;
            case "apps-uploading":
                _ = vm.InstallBytesAsync("desk-note-1.0.0.tgz", Package("sim.demo.note", "Desk Note", "1.0.0"), holdUpload: true);
                break;
            case "apps-url":
                _ = vm.InstallFromUrlCommand.ExecuteAsync(null);
                break;
            case "apps-queue":
                var request = new BarUnleashed.Core.Models.AppQueueAddRequest
                {
                    Operations =
                    [
                        new() { AppId = "com.example.ticker", Operation = BarUnleashed.Core.Models.AppQueueOperation.InstallFrom("https://example.com/ticker.tgz") },
                        new() { AppId = "com.example.quotes", Operation = BarUnleashed.Core.Models.AppQueueOperation.InstallFrom("https://example.com/quotes.tgz", "2.0.1") },
                    ],
                };
                await vm.Session.RunAsync((c, t) => c.Apps.EnqueueAsync(request, t), ct: ct);
                await vm.RefreshCommand.ExecuteAsync(null);
                break;
            case "apps-drag":
                vm.IsDragOver = true;
                break;
        }
    }
}
