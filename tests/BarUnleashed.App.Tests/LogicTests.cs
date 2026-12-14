// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App;
using BarUnleashed.App.Controls;
using BarUnleashed.App.Pages;
using BarUnleashed.App.Pages.Timer;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Models;

namespace BarUnleashed.App.Tests;

public class LogicTests
{
    [Fact]
    public void Options_parse_screenshot_switches()
    {
        var o = AppOptions.Parse(["--sim", "rest-phase", "--screen", "timer", "--advanced", "--size", "820x900", "--screenshot", "a.png"]);
        Assert.True(o.Simulator);
        Assert.Equal("rest-phase", o.SimulatorScenario);
        Assert.Equal("timer", o.Screen);
        Assert.True(o.Advanced);
        Assert.Equal(820, o.Width);
        Assert.Equal(900, o.Height);
        Assert.True(o.IsHeadless);
    }

    [Fact]
    public void Options_sim_without_scenario_uses_default()
    {
        var o = AppOptions.Parse(["--sim", "--screen", "home"]);
        Assert.Equal("default", o.SimulatorScenario);
        Assert.Equal("home", o.Screen);
    }

    [Theory]
    [InlineData(5, "5m")]
    [InlineData(60, "1h")]
    [InlineData(95, "1h 35m")]
    [InlineData(1440, "24h")]
    public void Minutes_are_formatted_compactly(int minutes, string expected) =>
        Assert.Equal(expected, NumberStepper.FormatMinutes(minutes));

    [Fact]
    public void Theme_names_are_readable()
    {
        Assert.Equal("Low social battery", ThemeOption.From("low_social_battery").Name);
        Assert.Equal("Do not disturb", ThemeOption.From("dnd").Name);
    }

    [Fact]
    public void Editor_round_trips_an_interval_profile()
    {
        var profile = new BusyProfile
        {
            Id = "6f1d1e0e-6b52-4a5e-9a52-0d8e4b7c1a11",
            Title = "Deep work",
            TimerSettings = TimerSettings.Interval(TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(10), 3, false),
            BusyBarSettings = new BusyBarSettings { Theme = "my_custom_theme", ShowWorkPhaseOnly = true, TriggerSmartHome = false },
        };
        var editor = new TimerSettingsEditorViewModel();
        editor.Load(profile);
        var back = editor.ToProfile(profile);
        Assert.Equal(profile.Id, back.Id);
        Assert.Equal("Deep work", back.Title);
        Assert.Equal(TimerType.Interval, back.TimerSettings.Type);
        Assert.Equal(50 * 60_000, back.TimerSettings.IntervalWorkMs);
        Assert.Equal(10 * 60_000, back.TimerSettings.IntervalRestMs);
        Assert.Equal(3, back.TimerSettings.IntervalWorkCyclesCount);
        Assert.False(back.TimerSettings.IsAutostartEnabled);
        Assert.Equal("my_custom_theme", back.BusyBarSettings.Theme);
        Assert.True(back.BusyBarSettings.ShowWorkPhaseOnly);
        Assert.False(back.BusyBarSettings.TriggerSmartHome);
    }

    [Fact]
    public void Editor_builds_simple_and_infinite_settings()
    {
        var editor = new TimerSettingsEditorViewModel { ModeIndex = 0, TotalMinutes = 45 };
        Assert.Equal(45 * 60_000, editor.ToTimerSettings().TotalTimeMs);
        editor.ModeIndex = 2;
        Assert.Equal(TimerType.Infinite, editor.ToTimerSettings().Type);
    }

    [Theory]
    [InlineData(4, "4 s")]
    [InlineData(440, "7 min 20 s")]
    [InlineData(-3700, "1 h 1 min")]
    public void Clock_offsets_read_naturally(int seconds, string expected) =>
        Assert.Equal(expected, SessionBanners.FormatOffset(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Page_catalog_has_unique_ids_and_built_pages()
    {
        var ids = PageCatalog.All.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var built in new[] { PageIds.Settings, PageIds.Wifi, PageIds.Firmware, PageIds.Apps, PageIds.FindLan })
            Assert.Contains(PageCatalog.All, p => p.Id == built && !p.IsPlaceholder);
        Assert.Contains(PageCatalog.All, p => p.Id == PageIds.Timer && !p.IsPlaceholder);
    }

    [Fact]
    public void Every_page_icon_exists_in_the_resources()
    {
        var root = RepoPaths.App;
        var xaml = File.ReadAllText(Path.Combine(root, "Styles", "Icons.axaml")) + File.ReadAllText(Path.Combine(root, "Styles", "Theme.axaml"));
        foreach (var p in PageCatalog.All)
            Assert.Contains($"x:Key=\"{p.Icon}\"", xaml);
    }

    [Fact]
    public void Ui_strings_have_no_long_dashes()
    {
        foreach (var f in typeof(Strings).GetFields())
        {
            var v = (string)f.GetValue(null)!;
            Assert.DoesNotContain((char)0x2013, v);
            Assert.DoesNotContain((char)0x2014, v);
        }
    }
}
