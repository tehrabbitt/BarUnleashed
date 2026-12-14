// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Services;

/// <summary>Portable settings file next to the exe, wrapping the Core <see cref="SettingsStore"/>.</summary>
public sealed partial class SettingsService : ObservableObject
{
    public const string FileName = "BarUnleashed.settings.json";
    private const string KeyStartMinimized = "start_minimized";
    private const string KeyMinimizeToTray = "minimize_to_tray";

    private readonly bool _persist;

    public SettingsService(string? path = null, bool persist = true)
    {
        _persist = persist;
        Store = new SettingsStore(path ?? Path.Combine(AppContext.BaseDirectory, FileName));
        try { Store.Load(); }
        catch (Exception) { /* unreadable or locked file: run with defaults */ }
        AdvancedMode = Store.Current.Preferences.AdvancedMode;
    }

    public SettingsStore Store { get; }
    public AppSettings Current => Store.Current;

    [ObservableProperty] public partial bool AdvancedMode { get; set; }

    partial void OnAdvancedModeChanged(bool value)
    {
        Current.Preferences.AdvancedMode = value;
        Save();
    }

    public bool AutoSetDeviceClock
    {
        get => Current.Preferences.AutoSetDeviceClock;
        set { Current.Preferences.AutoSetDeviceClock = value; Save(); OnPropertyChanged(); }
    }

    public bool StartMinimized
    {
        get => GetBool(KeyStartMinimized, false);
        set { SetBool(KeyStartMinimized, value); OnPropertyChanged(); }
    }

    public bool MinimizeToTray
    {
        get => GetBool(KeyMinimizeToTray, true);
        set { SetBool(KeyMinimizeToTray, value); OnPropertyChanged(); }
    }

    /// <summary>Free form value for pages and modules. Prefix keys with your page or module id.</summary>
    public string? Get(string key) => Current.Preferences.Extra.TryGetValue(key, out var v) ? v : null;

    public void Set(string key, string? value)
    {
        if (value is null) Current.Preferences.Extra.Remove(key);
        else Current.Preferences.Extra[key] = value;
        Save();
    }

    public bool GetBool(string key, bool fallback) => Get(key) is { } v && bool.TryParse(v, out var b) ? b : fallback;

    public void SetBool(string key, bool value) => Set(key, value.ToString(CultureInfo.InvariantCulture));

    public void Save()
    {
        if (!_persist) return;
        try { Store.Save(); }
        catch (Exception) { /* read-only folder: keep the values for this run */ }
    }
}
