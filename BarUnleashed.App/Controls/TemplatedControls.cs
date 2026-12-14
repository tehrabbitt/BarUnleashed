// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace BarUnleashed.App.Controls;

/// <summary>Row with icon, title, optional description, value text, trailing content and an optional chevron.</summary>
public class SettingRow : Button
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<SettingRow, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Description));
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Value));
    public static readonly StyledProperty<bool> ShowChevronProperty = AvaloniaProperty.Register<SettingRow, bool>(nameof(ShowChevron));
    public static readonly StyledProperty<bool> MonoValueProperty = AvaloniaProperty.Register<SettingRow, bool>(nameof(MonoValue));

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public string? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public bool ShowChevron { get => GetValue(ShowChevronProperty); set => SetValue(ShowChevronProperty, value); }
    public bool MonoValue { get => GetValue(MonoValueProperty); set => SetValue(MonoValueProperty, value); }

    protected override Type StyleKeyOverride => typeof(SettingRow);
}

/// <summary>Section title with an optional description and trailing content (for example a button).</summary>
public class SectionHeader : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SectionHeader, string?>(nameof(Title));
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<SectionHeader, string?>(nameof(Description));

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
}

/// <summary>Small rounded chip with a coloured dot or icon and a label (connection, battery, status).</summary>
public class StatusChip : ContentControl
{
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<StatusChip, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusChip, string?>(nameof(Text));
    public static readonly StyledProperty<IBrush?> DotBrushProperty = AvaloniaProperty.Register<StatusChip, IBrush?>(nameof(DotBrush));

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public IBrush? DotBrush { get => GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
}

/// <summary>Minus, value, plus. Used for durations and cycle counts. The value is shown in JetBrains Mono.</summary>
public class NumberStepper : TemplatedControl
{
    public static readonly StyledProperty<int> ValueProperty =
        AvaloniaProperty.Register<NumberStepper, int>(nameof(Value), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay, coerce: CoerceValue);
    public static readonly StyledProperty<int> MinimumProperty = AvaloniaProperty.Register<NumberStepper, int>(nameof(Minimum));
    public static readonly StyledProperty<int> MaximumProperty = AvaloniaProperty.Register<NumberStepper, int>(nameof(Maximum), 100);
    public static readonly StyledProperty<int> StepProperty = AvaloniaProperty.Register<NumberStepper, int>(nameof(Step), 1);
    public static readonly StyledProperty<bool> IsDurationProperty = AvaloniaProperty.Register<NumberStepper, bool>(nameof(IsDuration));
    public static readonly DirectProperty<NumberStepper, string> DisplayTextProperty =
        AvaloniaProperty.RegisterDirect<NumberStepper, string>(nameof(DisplayText), o => o.DisplayText);

    private string _displayText = "0";

    static NumberStepper()
    {
        ValueProperty.Changed.AddClassHandler<NumberStepper>((s, _) => s.UpdateText());
        IsDurationProperty.Changed.AddClassHandler<NumberStepper>((s, _) => s.UpdateText());
    }

    public NumberStepper()
    {
        DecrementCommand = new Cmd(() => Value = Math.Max(Minimum, Value - Step));
        IncrementCommand = new Cmd(() => Value = Math.Min(Maximum, Value + Step));
        UpdateText();
    }

    public int Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public int Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    /// <summary>Treat the value as minutes and show it as "25m" or "1h 30m".</summary>
    public bool IsDuration { get => GetValue(IsDurationProperty); set => SetValue(IsDurationProperty, value); }
    public string DisplayText { get => _displayText; private set => SetAndRaise(DisplayTextProperty, ref _displayText, value); }
    public ICommand DecrementCommand { get; }
    public ICommand IncrementCommand { get; }

    private static int CoerceValue(AvaloniaObject o, int v)
    {
        var s = (NumberStepper)o;
        return Math.Clamp(v, s.Minimum, Math.Max(s.Minimum, s.Maximum));
    }

    private void UpdateText() => DisplayText = IsDuration ? FormatMinutes(Value) : Value.ToString(CultureInfo.InvariantCulture);

    public static string FormatMinutes(int minutes)
    {
        var h = minutes / 60;
        var m = minutes % 60;
        if (h == 0) return string.Create(CultureInfo.InvariantCulture, $"{m}m");
        return m == 0 ? string.Create(CultureInfo.InvariantCulture, $"{h}h") : string.Create(CultureInfo.InvariantCulture, $"{h}h {m}m");
    }

    private sealed class Cmd(Action a) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => a();
    }
}

/// <summary>Pill shaped single choice control. Bind ItemsSource and SelectedIndex or SelectedItem.</summary>
public class SegmentedControl : ListBox
{
    protected override Type StyleKeyOverride => typeof(SegmentedControl);
}

/// <summary>Indeterminate spinner drawn as a rotating arc.</summary>
public class Spinner : TemplatedControl
{
}
