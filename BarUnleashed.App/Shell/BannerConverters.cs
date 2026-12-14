// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Data.Converters;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Shell;

public static class BannerConverters
{
    public static readonly IValueConverter IsWarning = new FuncValueConverter<BannerKind, bool>(k => k == BannerKind.Warning);
    public static readonly IValueConverter IsError = new FuncValueConverter<BannerKind, bool>(k => k == BannerKind.Error);
    public static readonly IValueConverter IsAccent = new FuncValueConverter<BannerKind, bool>(k => k == BannerKind.Accent);
    public static readonly IValueConverter ToastSuccess = new FuncValueConverter<ToastKind, bool>(k => k == ToastKind.Success);
    public static readonly IValueConverter ToastWarning = new FuncValueConverter<ToastKind, bool>(k => k == ToastKind.Warning);
    public static readonly IValueConverter ToastError = new FuncValueConverter<ToastKind, bool>(k => k == ToastKind.Error);
}
