// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace BarUnleashed.App.Controls;

/// <summary>
/// Reflowing panel: as many equal columns as fit at <see cref="MinItemWidth"/>, items stretched to fill the row.
/// Use it for tiles and cards instead of fixed grids.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty = AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(MinItemWidth), 220);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(Spacing), 14);
    public static readonly StyledProperty<int> MaxColumnsProperty = AvaloniaProperty.Register<AdaptiveGrid, int>(nameof(MaxColumns), 6);

    static AdaptiveGrid() => AffectsMeasure<AdaptiveGrid>(MinItemWidthProperty, SpacingProperty, MaxColumnsProperty);

    public double MinItemWidth { get => GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public int MaxColumns { get => GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private (int Columns, double ItemWidth) Layout(double width)
    {
        if (double.IsInfinity(width)) width = MinItemWidth * 3 + Spacing * 2;
        var cols = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
        cols = Math.Clamp(cols, 1, Math.Max(1, MaxColumns));
        var visible = Children.Count(c => c.IsVisible);
        if (visible > 0) cols = Math.Min(cols, visible);
        var itemWidth = Math.Max(0, (width - Spacing * (cols - 1)) / cols);
        return (cols, itemWidth);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (cols, w) = Layout(availableSize.Width);
        double total = 0, rowH = 0;
        var i = 0;
        foreach (var c in Children)
        {
            if (!c.IsVisible) continue;
            c.Measure(new Size(w, double.PositiveInfinity));
            rowH = Math.Max(rowH, c.DesiredSize.Height);
            if (++i % cols == 0) { total += rowH + Spacing; rowH = 0; }
        }
        if (i % cols != 0) total += rowH; else if (i > 0) total -= Spacing;
        var width = double.IsInfinity(availableSize.Width) ? cols * w + (cols - 1) * Spacing : availableSize.Width;
        return new Size(width, Math.Max(0, total));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (cols, w) = Layout(finalSize.Width);
        var visible = Children.Where(c => c.IsVisible).ToList();
        double y = 0;
        for (var start = 0; start < visible.Count; start += cols)
        {
            var row = visible.Skip(start).Take(cols).ToList();
            var h = row.Max(c => c.DesiredSize.Height);
            for (var k = 0; k < row.Count; k++)
                row[k].Arrange(new Rect(k * (w + Spacing), y, w, h));
            y += h + Spacing;
        }
        return finalSize;
    }
}
