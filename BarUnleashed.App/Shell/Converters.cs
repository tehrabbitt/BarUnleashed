// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace BarUnleashed.App.Shell;

public static class Converters
{
    /// <summary>Resource key ("Icon.Timer") to the StreamGeometry it names.</summary>
    public static readonly IValueConverter Icon = new FuncValueConverter<string?, Geometry?>(key =>
        key is not null && Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var g) == true ? g as Geometry : null);

    /// <summary>Resource key ("Brush.Accent") to the brush it names.</summary>
    public static readonly IValueConverter Brush = new FuncValueConverter<string?, IBrush?>(key =>
        key is not null && Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var b) == true ? b as IBrush : null);

    public static readonly IValueConverter Upper = new FuncValueConverter<string?, string?>(s => s?.ToUpper(CultureInfo.CurrentCulture));

    public static readonly IValueConverter Percent = new FuncValueConverter<double, double>(v => v * 100);
}
