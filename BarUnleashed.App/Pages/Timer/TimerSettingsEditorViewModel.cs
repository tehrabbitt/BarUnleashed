// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Pages.Timer;

public sealed record ThemeOption(string Id, string Name)
{
    public static ThemeOption From(string id)
    {
        var words = id.Replace('_', ' ').Trim();
        var name = words.Length == 0 ? id : char.ToUpper(words[0], CultureInfo.CurrentCulture) + words[1..];
        if (id == "dnd") name = Strings.ThemeDnd;
        return new ThemeOption(id, name);
    }

    public override string ToString() => Name;
}

/// <summary>Editable timer settings shared by quick start and the profile editor.</summary>
public sealed partial class TimerSettingsEditorViewModel : ObservableObject
{
    public static readonly string[] Modes = [Strings.TimerSimple, Strings.TimerInterval, Strings.TimerInfinite];

    public TimerSettingsEditorViewModel()
    {
        Themes = TimerLimits.StockThemes.Select(ThemeOption.From).ToList();
        SelectedTheme = Themes[0];
    }

    public IReadOnlyList<string> ModeNames => Modes;
    public List<ThemeOption> Themes { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimple), nameof(IsInterval), nameof(IsInfinite), nameof(ModeHelp), nameof(Type))]
    public partial int ModeIndex { get; set; } = 1;

    [ObservableProperty] public partial int TotalMinutes { get; set; } = (int)TimerLimits.SimpleDefault.TotalMinutes;
    [ObservableProperty] public partial int WorkMinutes { get; set; } = 25;
    [ObservableProperty] public partial int RestMinutes { get; set; } = (int)TimerLimits.RestDefault.TotalMinutes;
    [ObservableProperty] public partial int Cycles { get; set; } = 4;
    [ObservableProperty] public partial bool Autostart { get; set; } = true;
    [ObservableProperty] public partial ThemeOption SelectedTheme { get; set; }
    [ObservableProperty] public partial bool ShowWorkPhaseOnly { get; set; }
    [ObservableProperty] public partial bool TriggerSmartHome { get; set; } = true;
    [ObservableProperty] public partial string Title { get; set; } = "";

    public bool IsSimple => ModeIndex == 0;
    public bool IsInterval => ModeIndex == 1;
    public bool IsInfinite => ModeIndex == 2;

    public int SimpleMin => (int)TimerLimits.SimpleMin.TotalMinutes;
    public int SimpleMax => (int)TimerLimits.SimpleMax.TotalMinutes;
    public int PhaseMin => (int)TimerLimits.IntervalPhaseMin.TotalMinutes;
    public int PhaseMax => (int)TimerLimits.IntervalPhaseMax.TotalMinutes;
    public int CyclesMin => TimerLimits.CyclesMin;
    public int CyclesMax => TimerLimits.CyclesMax;

    public string ModeHelp => ModeIndex switch
    {
        0 => Strings.TimerSimpleHelp,
        1 => Strings.TimerIntervalHelp,
        _ => Strings.TimerInfiniteHelp,
    };

    public TimerType Type => ModeIndex switch { 0 => TimerType.Simple, 1 => TimerType.Interval, _ => TimerType.Infinite };

    public TimerSettings ToTimerSettings() => Type switch
    {
        TimerType.Simple => TimerSettings.Simple(TimeSpan.FromMinutes(TotalMinutes)),
        TimerType.Interval => TimerSettings.Interval(TimeSpan.FromMinutes(WorkMinutes), TimeSpan.FromMinutes(RestMinutes), Cycles, Autostart),
        _ => TimerSettings.Infinite(),
    };

    public BusyBarSettings ToBarSettings() => new()
    {
        Theme = SelectedTheme.Id,
        ShowWorkPhaseOnly = ShowWorkPhaseOnly,
        TriggerSmartHome = TriggerSmartHome,
    };

    public void Load(BusyProfile profile)
    {
        var t = profile.TimerSettings;
        ModeIndex = t.Type switch { TimerType.Simple => 0, TimerType.Interval => 1, _ => 2 };
        if (t.TotalTimeMs is { } total) TotalMinutes = (int)(total / 60000);
        if (t.IntervalWorkMs is { } w) WorkMinutes = (int)(w / 60000);
        if (t.IntervalRestMs is { } r) RestMinutes = (int)(r / 60000);
        if (t.IntervalWorkCyclesCount is { } c) Cycles = c;
        if (t.IsAutostartEnabled is { } a) Autostart = a;
        var theme = profile.BusyBarSettings.Theme;
        if (Themes.All(x => x.Id != theme)) Themes = [.. Themes, ThemeOption.From(theme)];
        OnPropertyChanged(nameof(Themes));
        SelectedTheme = Themes.First(x => x.Id == theme);
        ShowWorkPhaseOnly = profile.BusyBarSettings.ShowWorkPhaseOnly;
        TriggerSmartHome = profile.BusyBarSettings.TriggerSmartHome;
        Title = profile.Title;
    }

    public BusyProfile ToProfile(BusyProfile? basis) => new()
    {
        Id = string.IsNullOrEmpty(basis?.Id) ? TimerValidation.NewCardId() : basis!.Id,
        SortOrder = basis?.SortOrder ?? 0,
        Title = Title.Trim(),
        TimerSettings = ToTimerSettings(),
        BusyBarSettings = ToBarSettings(),
    };
}
