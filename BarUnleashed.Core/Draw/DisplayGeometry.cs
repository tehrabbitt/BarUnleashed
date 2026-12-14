// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Draw;

public static class DisplayGeometry
{
    public const int FrontWidth = 72;
    public const int FrontHeight = 16;
    /// <summary>Front frame buffer: B, G, R per pixel.</summary>
    public const int FrontBytesPerPixel = 3;
    public const int FrontFrameBytes = FrontWidth * FrontHeight * FrontBytesPerPixel;

    public const int BackWidth = 160;
    public const int BackHeight = 80;
    /// <summary>Back snapshot: 16 grey levels, two pixels per byte, low nibble first.</summary>
    public const int BackFrameBytes = BackWidth * BackHeight / 2;
    public const int BackGreyLevels = 16;

    public static (int Width, int Height) SizeOf(DisplayId display) =>
        display == DisplayId.Front ? (FrontWidth, FrontHeight) : (BackWidth, BackHeight);

    public static (int Width, int Height) SizeOf(DisplayTarget target) =>
        target == DisplayTarget.Back ? (BackWidth, BackHeight) : (FrontWidth, FrontHeight);

    /// <summary>Nominal pixel height of each draw font, for layout previews.</summary>
    public static int FontHeight(DrawFont font) => font switch
    {
        DrawFont.Tiny => 4,
        DrawFont.Small => 5,
        DrawFont.Normal or DrawFont.Condensed or DrawFont.Bold or DrawFont.Superscript => 7,
        DrawFont.Large => 9,
        DrawFont.ExtraLarge => 10,
        DrawFont.Global => 11,
        _ => 7,
    };
}
