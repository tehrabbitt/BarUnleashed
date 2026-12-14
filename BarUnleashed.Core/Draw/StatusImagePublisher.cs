// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Draw;

/// <summary>
/// Shows a pixel buffer on a display: encode as PNG, upload as an asset, then draw one image element.
/// There is no raw frame buffer endpoint, so this is the documented path.
/// </summary>
public static class StatusImagePublisher
{
    public const string DefaultApplicationName = "busybar_win";
    public const string DefaultElementId = "status";

    public static async Task<DrawRequest> ShowAsync(IBusyBarClient client, PixelBuffer image, StatusImageOptions? options = null,
        IProgress<long>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(image);
        var o = options ?? new StatusImageOptions();
        if (!image.FitsOn(o.Display))
            throw new ArgumentException("Image is larger than the target display.", nameof(image));

        var png = PngEncoder.Encode(image, o.Display == DisplayTarget.Back ? PngEncoder.ColorMode.Grey : PngEncoder.ColorMode.Rgba);
        using (var ms = new MemoryStream(png, writable: false))
            await client.Assets.UploadAsync(o.ApplicationName, o.FileName, ms, png.Length, progress, ct).ConfigureAwait(false);

        var request = BuildDrawRequest(o);
        await client.Assets.DrawAsync(request, ct).ConfigureAwait(false);
        return request;
    }

    public static DrawRequest BuildDrawRequest(StatusImageOptions o) => new()
    {
        ApplicationName = o.ApplicationName,
        Priority = o.Priority,
        LedNotificationColor = o.LedNotificationColor,
        Elements =
        [
            new ImageElement
            {
                Id = o.ElementId,
                Path = o.FileName,
                X = 0,
                Y = 0,
                Align = DrawAlign.TopLeft,
                Display = o.Display,
                Timeout = o.Timeout,
            },
        ],
    };

    public static Task HideAsync(IBusyBarClient client, string applicationName = DefaultApplicationName, CancellationToken ct = default) =>
        client.Assets.ClearDrawAsync(applicationName, null, ct);
}

public sealed record StatusImageOptions
{
    public string ApplicationName { get; init; } = StatusImagePublisher.DefaultApplicationName;
    public string FileName { get; init; } = "status.png";
    public string ElementId { get; init; } = StatusImagePublisher.DefaultElementId;
    public DisplayTarget Display { get; init; } = DisplayTarget.Front;
    /// <summary>Seconds, 0 = until removed.</summary>
    public int Timeout { get; init; }
    public int? Priority { get; init; }
    public string? LedNotificationColor { get; init; }
}
