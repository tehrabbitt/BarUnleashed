// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using BarUnleashed.App.Modules;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;

namespace BarUnleashed.App.Services;

/// <summary>Notification area icon with the remaining time in its tooltip and the timer controls in its menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly AppServices _services;
    private readonly Action _open;
    private readonly Action _quit;
    private readonly Dictionary<string, WindowIcon> _icons = new();
    private readonly TrayIcon _tray;
    private readonly NativeMenuItem _start, _pause, _skip, _stop;
    private readonly List<(TrayMenuItem Item, NativeMenuItem Native)> _moduleItems = [];
    private string _lastTip = "";
    private string _lastIcon = "";

    public TrayService(AppServices services, Action open, Action quit)
    {
        _services = services;
        _open = open;
        _quit = quit;

        var openItem = new NativeMenuItem(Strings.TrayOpen);
        openItem.Click += (_, _) => _open();
        _start = new NativeMenuItem(Strings.TrayStart);
        _start.Click += (_, _) => _ = services.Timer.StartProfileAsync(ProfileSlot.Busy);
        _pause = new NativeMenuItem(Strings.TrayPause);
        _pause.Click += (_, _) => _ = services.Timer.TogglePauseAsync();
        _skip = new NativeMenuItem(Strings.TraySkip);
        _skip.Click += (_, _) => _ = services.Timer.SkipAsync();
        _stop = new NativeMenuItem(Strings.TrayStop);
        _stop.Click += (_, _) => _ = services.Timer.StopAsync();
        var quitItem = new NativeMenuItem(Strings.TrayQuit);
        quitItem.Click += (_, _) => _quit();

        var menu = new NativeMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_start);
        menu.Items.Add(_pause);
        menu.Items.Add(_skip);
        menu.Items.Add(_stop);
        var moduleItems = services.Modules.SelectMany(m => m.TrayItems).OrderBy(i => i.Order).ToList();
        if (moduleItems.Count > 0)
        {
            menu.Items.Add(new NativeMenuItemSeparator());
            foreach (var item in moduleItems)
            {
                var native = new NativeMenuItem(item.Header);
                native.Click += (_, _) => item.OnClick();
                menu.Items.Add(native);
                _moduleItems.Add((item, native));
            }
        }
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(quitItem);

        _tray = new TrayIcon { Menu = menu, ToolTipText = Strings.TrayOffline, Icon = Icon("idle"), IsVisible = true };
        _tray.Clicked += (_, _) => _open();
        if (Application.Current is { } app) TrayIcon.SetIcons(app, [_tray]);

        services.Timer.Changed += (_, _) => Update();
        services.Session.PropertyChanged += (_, _) => Update();
        Update();
    }

    private WindowIcon Icon(string name)
    {
        if (_icons.TryGetValue(name, out var icon)) return icon;
        using var s = AssetLoader.Open(new Uri($"avares://BarUnleashed/Assets/Icons/tray-{name}.png"));
        return _icons[name] = new WindowIcon(s);
    }

    public string ToolTip => _lastTip;

    private void Update()
    {
        var t = _services.Timer;
        var connected = _services.Session.IsConnected;
        var tip = !connected ? Strings.TrayOffline : t.State switch
        {
            TimerUiState.Running when t.IsInfinite => Strings.TrayInfinite,
            TimerUiState.Running => Format(Strings.TrayRunning, t.RemainingText, t),
            TimerUiState.Paused or TimerUiState.PhaseEnded => Format(Strings.TrayPausedText, t.RemainingText, t),
            _ => Strings.TrayIdle,
        };
        if (tip != _lastTip) { _tray.ToolTipText = tip; _lastTip = tip; }

        var icon = !connected ? "idle" : t.State switch
        {
            TimerUiState.Running => t.Phase == TimerPhase.Rest ? "rest" : "work",
            TimerUiState.Paused or TimerUiState.PhaseEnded => "paused",
            _ => "idle",
        };
        if (icon != _lastIcon) { _tray.Icon = Icon(icon); _lastIcon = icon; }

        _start.IsEnabled = connected && !t.IsActive;
        _pause.IsEnabled = connected && t.IsActive;
        _pause.Header = t.State is TimerUiState.Paused or TimerUiState.PhaseEnded ? Strings.TrayResume : Strings.TrayPause;
        _skip.IsEnabled = connected && t.IsActive && t.View.Type == TimerType.Interval;
        _stop.IsEnabled = connected && t.IsActive;
        foreach (var (item, native) in _moduleItems) native.IsEnabled = item.IsEnabled?.Invoke() ?? true;
    }

    private static string Format(string pattern, string remaining, TimerFacade t)
    {
        var text = string.Format(CultureInfo.CurrentCulture, pattern, remaining);
        return string.IsNullOrEmpty(t.CycleText) ? text : $"{text} ({t.PhaseLabel.ToLowerInvariant()}, {t.CycleText.ToLowerInvariant()})";
    }

    public void Dispose()
    {
        _tray.IsVisible = false;
        _tray.Dispose();
    }
}
