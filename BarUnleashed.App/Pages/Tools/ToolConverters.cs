// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Data.Converters;

namespace BarUnleashed.App.Pages.Tools;

public static class ToolConverters
{
    public static readonly IValueConverter SupportedOpacity = new FuncValueConverter<bool, double>(b => b ? 1.0 : 0.45);
}
