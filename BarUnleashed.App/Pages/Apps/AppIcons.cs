// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Media.Imaging;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;

namespace BarUnleashed.App.Pages.Apps;

/// <summary>Reads app icons (appmeta/icon_front_8x8.png) from the bar's storage.</summary>
public static class AppIcons
{
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.Ordinal);

    public static async Task<Bitmap?> LoadAsync(DeviceSession session, string? path, string? cacheTag, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !StoragePaths.IsValid(path)) return null;
        var key = path + "|" + cacheTag;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var bytes = await session.RunAsync((c, t) => c.Storage.ReadAsync(path, t), toastErrors: false, ct);
        if (bytes is null || bytes.Length == 0 || bytes.Length > 256 * 1024) return null;
        try
        {
            var bmp = new Bitmap(new MemoryStream(bytes));
            Cache[key] = bmp;
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
