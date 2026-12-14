// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;

namespace BarUnleashed.App.Shell;

public static class UiHelpers
{
    public static TopLevel? MainTopLevel =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow ?? App.HeadlessWindow;

    public static async Task<bool> CopyTextAsync(string text)
    {
        var clipboard = MainTopLevel?.Clipboard;
        if (clipboard is null) return false;
        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
