// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Settings;

public sealed partial class NameEditorViewModel : ObservableObject
{
    public const int MaxLength = 20;
    private readonly AppServices _services;

    public NameEditorViewModel(AppServices services, string current)
    {
        _services = services;
        Text = current;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Counter), nameof(CanSave), nameof(IsOverLimit))]
    public partial string Text { get; set; } = "";

    [ObservableProperty] public partial string Error { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanSave))] public partial bool IsSaving { get; private set; }

    public string Counter => string.Format(CultureInfo.CurrentCulture, SettingsStrings.NameCounter, Text.Length);
    public bool IsOverLimit => Text.Length > MaxLength;
    public bool CanSave => !IsSaving && Text.Length > 0;
    public bool HasError => Error.Length > 0;

    partial void OnTextChanged(string value) => Error = "";
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    public static string? LocalError(string name) =>
        name.Length == 0 ? SettingsStrings.NameEmpty
        : name.Length > MaxLength ? SettingsStrings.NameTooLong
        : name.Trim().Length == 0 ? SettingsStrings.NameOnlySpaces
        : null;

    public static string DeviceError(BusyBarApiException ex) =>
        ex.ErrorIs("Name is empty") ? SettingsStrings.NameEmpty
        : ex.ErrorIs("Name is too long") ? SettingsStrings.NameTooLong
        : ex.ErrorIs("Name contains disallowed character") ? SettingsStrings.NameBadChar
        : ex.ErrorIs("Name consists of only spaces") ? SettingsStrings.NameOnlySpaces
        : SettingsStrings.NameRejected;

    [RelayCommand]
    private async Task Save()
    {
        var name = Text;
        if (LocalError(name) is { } local) { Error = local; return; }
        IsSaving = true;
        try
        {
            var result = await _services.Session.RunAsync<string>(async (c, ct) =>
            {
                try
                {
                    await c.Name.SetAsync(name, ct);
                    return "";
                }
                catch (BusyBarApiException ex) when ((int)ex.StatusCode == 400)
                {
                    return DeviceError(ex);
                }
            });
            if (result is null) return;
            if (result.Length > 0) { Error = result; return; }
            _services.Dialogs.ShowToast(SettingsStrings.NameSaved, ToastKind.Success);
            _services.Dialogs.CloseSheet(name);
        }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() => _services.Dialogs.CloseSheet(null);
}

public sealed class TimezoneItem
{
    public required string Name { get; init; }
    public required string City { get; init; }
    public required string Offset { get; init; }
    public string? Abbr { get; init; }
    public int OffsetMinutes { get; init; }
    public bool IsCurrent { get; init; }
    public string Detail => string.IsNullOrEmpty(Abbr) || Abbr == Offset ? Offset : $"{Offset}  {Abbr}";
    public string Label => City == Offset ? City : $"{City}, {Offset}";

    public static string CityOf(string name)
    {
        var slash = name.LastIndexOf('/');
        return (slash >= 0 ? name[(slash + 1)..] : name).Replace('_', ' ');
    }

    public static string FormatOffset(int minutes)
    {
        if (minutes == 0) return "UTC";
        var sign = minutes < 0 ? "-" : "+";
        var a = Math.Abs(minutes);
        return a % 60 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"UTC{sign}{a / 60}")
            : string.Create(CultureInfo.InvariantCulture, $"UTC{sign}{a / 60}:{a % 60:00}");
    }

    public static int ParseOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var t = text.Trim();
        if (t.StartsWith("UTC", StringComparison.OrdinalIgnoreCase)) t = t[3..];
        if (t.Length == 0) return 0;
        var sign = t[0] == '-' ? -1 : 1;
        t = t.TrimStart('+', '-');
        var parts = t.Split(':');
        int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h);
        var m = 0;
        if (parts.Length > 1) int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m);
        else if (parts[0].Length == 4) { h = int.Parse(parts[0][..2], CultureInfo.InvariantCulture); m = int.Parse(parts[0][2..], CultureInfo.InvariantCulture); }
        return sign * (h * 60 + m);
    }

    public static TimezoneItem From(TimezoneInfo tz, string? current)
    {
        var minutes = ParseOffset(tz.Offset);
        return new TimezoneItem
        {
            Name = tz.Name,
            City = CityOf(tz.Name),
            OffsetMinutes = minutes,
            Offset = FormatOffset(minutes),
            Abbr = tz.Abbr,
            IsCurrent = tz.Name == current,
        };
    }
}

public sealed partial class TimezonePickerViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly List<TimezoneItem> _all;

    public TimezonePickerViewModel(AppServices services, IEnumerable<TimezoneItem> items)
    {
        _services = services;
        _all = items.OrderBy(i => i.OffsetMinutes).ThenBy(i => i.City, StringComparer.CurrentCultureIgnoreCase).ToList();
        Filter();
    }

    public ObservableCollection<TimezoneItem> Items { get; } = [];

    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial bool IsSaving { get; private set; }

    public bool IsEmpty => Items.Count == 0;

    partial void OnQueryChanged(string value) => Filter();

    private void Filter()
    {
        var q = Query.Trim();
        Items.Clear();
        foreach (var i in _all)
            if (q.Length == 0
                || i.City.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || i.Offset.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (i.Abbr?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                Items.Add(i);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task Select(TimezoneItem item)
    {
        if (IsSaving) return;
        IsSaving = true;
        try
        {
            if (await _services.Session.RunAsync((c, ct) => c.Time.SetTimezoneAsync(item.Name, ct)))
            {
                _services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, SettingsStrings.TimezoneSaved, item.City), ToastKind.Success);
                _services.Dialogs.CloseSheet(item);
            }
        }
        finally { IsSaving = false; }
    }
}

public sealed partial class MatterPairingViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _tick;

    public MatterPairingViewModel(AppServices services, SmartHomePairingPayload payload)
    {
        _services = services;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => UpdateCountdown();
        Apply(payload);
        _tick.Start();
    }

    [ObservableProperty] public partial string QrText { get; private set; } = "";
    [ObservableProperty] public partial string ManualCode { get; private set; } = "";
    [ObservableProperty] public partial string Countdown { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(QrOpacity))] public partial bool IsExpired { get; private set; }
    [ObservableProperty] public partial bool IsRenewing { get; private set; }
    [ObservableProperty] public partial string CopyText { get; private set; } = SettingsStrings.Copy;

    public DateTimeOffset? AvailableUntil { get; private set; }
    public double QrOpacity => IsExpired ? 0.2 : 1;

    private void Apply(SmartHomePairingPayload p)
    {
        QrText = p.QrCode;
        ManualCode = p.ManualCode;
        AvailableUntil = p.AvailableUntil is { } ms and > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        UpdateCountdown();
    }

    private void UpdateCountdown()
    {
        if (AvailableUntil is not { } until) { Countdown = ""; IsExpired = false; return; }
        var left = until - _services.Session.Clock.Now;
        IsExpired = left <= TimeSpan.Zero;
        Countdown = IsExpired
            ? SettingsStrings.MatterExpired
            : string.Format(CultureInfo.CurrentCulture, SettingsStrings.MatterExpires,
                left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : left.ToString(@"m\:ss", CultureInfo.InvariantCulture));
    }

    [RelayCommand]
    private async Task Copy()
    {
        if (await UiHelpers.CopyTextAsync(ManualCode))
        {
            CopyText = SettingsStrings.Copied;
            await Task.Delay(1600);
            CopyText = SettingsStrings.Copy;
        }
    }

    [RelayCommand]
    private async Task Renew()
    {
        IsRenewing = true;
        try
        {
            var p = await _services.Session.RunAsync((c, ct) => c.SmartHome.StartPairingAsync(ct));
            if (p is not null) Apply(p);
        }
        finally { IsRenewing = false; }
    }

    public void Stop() => _tick.Stop();
}
