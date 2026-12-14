// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace BarUnleashed.App.Shell;

public partial class MainWindow : Window
{
    public const double CompactBelow = 1100;

    public MainWindow()
    {
        InitializeComponent();
        FooterVersion.Text = "v" + AppInfo.Version;
    }

    public bool AllowClose { get; set; }

    /// <summary>Raised when the user closes the window while it should go to the tray instead.</summary>
    public event EventHandler? HideRequested;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty) ApplyWidth(Bounds.Width);
    }

    private void ApplyWidth(double width)
    {
        var compact = width < CompactBelow;
        if (DataContext is ShellViewModel vm) vm.IsCompact = compact;
        Rail.Width = compact ? 76 : 232;
        Rail.Padding = compact ? new Thickness(12, 6, 12, 16) : new Thickness(14, 6, 14, 16);
        Footer.IsVisible = !compact;
    }

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!AllowClose && HideRequested is not null && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            HideRequested.Invoke(this, EventArgs.Empty);
        }
        base.OnClosing(e);
    }
}

public static class AppInfo
{
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}
