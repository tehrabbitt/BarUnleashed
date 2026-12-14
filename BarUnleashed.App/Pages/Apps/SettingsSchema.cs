// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Apps;

/// <summary>
/// Settings form built from an app's appmeta/settings.json (format_version 1). Limits follow the firmware
/// parser in lib/js_app/js_app_settings.c: strings are measured in UTF-8 bytes (default max 64, absolute 255),
/// colours are #RRGGBB or #RRGGBBAA, times HH:MM or HH:MM:SS, groups nest up to 4 levels.
/// </summary>
public sealed class SettingsForm
{
    public const int MaxDepth = 4;

    private SettingsForm(int version, IReadOnlyList<SettingField> fields)
    {
        Version = version;
        Fields = fields;
        foreach (var f in All) f.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Version { get; }
    public IReadOnlyList<SettingField> Fields { get; }
    public event EventHandler? Changed;

    public IEnumerable<SettingField> All => Flatten(Fields);
    public bool IsValid => All.All(f => f.Error is null);
    public bool IsEmpty => Fields.Count == 0;

    public static SettingsForm Parse(string json) =>
        Parse(JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
              ?? throw new FormatException(AppsStrings.SchemaInvalid));

    public static SettingsForm Parse(JsonNode schema)
    {
        if (schema is not JsonObject root) throw new FormatException(AppsStrings.SchemaInvalid);
        var version = root["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;
        return new SettingsForm(version, ParseFields(root["fields"], 0));
    }

    private static List<SettingField> ParseFields(JsonNode? fields, int depth)
    {
        var list = new List<SettingField>();
        switch (fields)
        {
            case JsonObject obj:
                foreach (var (key, node) in obj)
                    if (node is JsonObject def) list.Add(ParseField(key, def, depth));
                break;
            case JsonArray arr:
                // Tolerated list form: [{ "id": ..., "title": ... }]
                foreach (var node in arr)
                    if (node is JsonObject def && Str(def["id"]) is { Length: > 0 } id) list.Add(ParseField(id, def, depth));
                break;
        }
        return list;
    }

    private static SettingField ParseField(string key, JsonObject def, int depth)
    {
        var label = Str(def["label"]) ?? Str(def["title"]) ?? key;
        var description = Str(def["description"]);
        var type = Str(def["type"]) ?? "";
        SettingField field = type switch
        {
            "boolean" => new BooleanField(Bool(def["default"]) ?? false),
            "integer" => new IntegerField(Long(def["default"]) ?? 0, Long(def["min"]) ?? int.MinValue, Long(def["max"]) ?? int.MaxValue, Math.Max(1, Long(def["step"]) ?? 1)),
            "string" => new StringField(Str(def["default"]) ?? "", (int)(Long(def["min_length"]) ?? 0),
                (int)Math.Min(StringField.AbsoluteMaxLength, Long(def["max_length"]) ?? StringField.DefaultMaxLength), Bool(def["sensitive"]) ?? false),
            "enum" => new EnumField(ParseOptions(def["options"]), Str(def["default"])),
            "color" => new ColorField(Str(def["default"]) ?? "#FFFFFF"),
            "time" => new TimeField(Str(def["default"]) ?? "00:00"),
            "geolocation" => new GeolocationField(GeoValue.From(def["default"]) ?? new GeoValue("auto", GeolocationField.AutoName, null, null)),
            "group" when depth < MaxDepth => new GroupField(ParseFields(def["fields"], depth + 1)),
            _ => new UnsupportedField(type, def["default"]?.DeepClone()),
        };
        field.Key = key;
        field.Label = label;
        field.Description = description;
        field.Depth = depth;
        return field;
    }

    private static List<EnumOption> ParseOptions(JsonNode? node) =>
        node is JsonArray arr
            ? arr.OfType<JsonObject>().Select(o => (Value: Str(o["value"]), Label: Str(o["label"])))
                 .Where(o => o.Value is not null).Select(o => new EnumOption(o.Value!, o.Label ?? o.Value!)).ToList()
            : [];

    public void Load(JsonObject? values)
    {
        foreach (var f in Fields) f.Load(values?[f.Key]);
    }

    public JsonObject ToValues()
    {
        var o = new JsonObject();
        foreach (var f in Fields) o[f.Key] = f.ToJson();
        return o;
    }

    public void ResetToDefaults()
    {
        foreach (var f in Fields) f.ResetToDefault();
    }

    private static IEnumerable<SettingField> Flatten(IEnumerable<SettingField> fields)
    {
        foreach (var f in fields)
        {
            yield return f;
            if (f is GroupField g)
                foreach (var c in Flatten(g.Children)) yield return c;
        }
    }

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    internal static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    internal static double? Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) ? d : null;

    internal static long? Long(JsonNode? n)
    {
        if (n is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        return v.TryGetValue<double>(out var d) && Math.Abs(d % 1) < double.Epsilon ? (long)d : null;
    }
}

public abstract partial class SettingField : ObservableObject
{
    public string Key { get; internal set; } = "";
    public string Label { get; internal set; } = "";
    public string? Description { get; internal set; }
    public int Depth { get; internal set; }
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    [ObservableProperty] public partial string? Error { get; protected set; }
    public bool HasError => Error is not null;

    public event EventHandler? Changed;

    public abstract JsonNode? ToJson();
    public abstract void Load(JsonNode? value);
    public abstract void ResetToDefault();

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

public sealed partial class BooleanField(bool defaultValue) : SettingField
{
    public bool Default { get; } = defaultValue;
    [ObservableProperty] public partial bool Value { get; set; } = defaultValue;

    partial void OnValueChanged(bool value) => RaiseChanged();
    public override JsonNode ToJson() => JsonValue.Create(Value);
    public override void Load(JsonNode? value) => Value = SettingsForm.Bool(value) ?? Default;
    public override void ResetToDefault() => Value = Default;
}

public sealed partial class IntegerField : SettingField
{
    public IntegerField(long defaultValue, long min, long max, long step)
    {
        Min = Math.Min(min, max);
        Max = Math.Max(min, max);
        Step = step;
        Default = Math.Clamp(defaultValue, Min, Max);
        Text = Format(Default);
    }

    public long Default { get; }
    public long Min { get; }
    public long Max { get; }
    public long Step { get; }

    [ObservableProperty] public partial string Text { get; set; }

    public string RangeText => (Min > int.MinValue, Max < int.MaxValue) switch
    {
        (true, true) => string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldRange, Format(Min), Format(Max)),
        (true, false) => string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldMin, Format(Min)),
        (false, true) => string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldMax, Format(Max)),
        _ => "",
    };

    public long? Value => long.TryParse(Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;

    partial void OnTextChanged(string value)
    {
        Error = Value switch
        {
            null => AppsStrings.FieldNotNumber,
            var v when v < Min || v > Max => string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldOutOfRange, Format(Min), Format(Max)),
            _ => null,
        };
        RaiseChanged();
    }

    [RelayCommand] private void Increment() => StepBy(1);
    [RelayCommand] private void Decrement() => StepBy(-1);

    private void StepBy(int direction)
    {
        var v = Value ?? Default;
        var next = direction > 0
            ? (long)(Math.Floor(v / (double)Step) + 1) * Step
            : (long)(Math.Ceiling(v / (double)Step) - 1) * Step;
        Text = Format(Math.Clamp(next, Min, Max));
    }

    private static string Format(long v) => v.ToString(CultureInfo.InvariantCulture);

    public override JsonNode ToJson() => JsonValue.Create(Value ?? Default);
    public override void Load(JsonNode? value) => Text = Format(SettingsForm.Long(value) ?? Default);
    public override void ResetToDefault() => Text = Format(Default);
}

public sealed partial class StringField : SettingField
{
    public const int DefaultMaxLength = 64;
    public const int AbsoluteMaxLength = 255;

    public StringField(string defaultValue, int minLength, int maxLength, bool sensitive)
    {
        Default = defaultValue;
        MinLength = Math.Max(0, minLength);
        MaxLength = Math.Max(MinLength, maxLength);
        Sensitive = sensitive;
        Value = defaultValue;
    }

    public string Default { get; }
    public int MinLength { get; }
    public int MaxLength { get; }
    public bool Sensitive { get; }
    public char PasswordChar => Sensitive ? '•' : '\0';

    [ObservableProperty] public partial string Value { get; set; }
    [ObservableProperty] public partial string CountText { get; private set; } = "";

    public static int Utf8Length(string? s) => Encoding.UTF8.GetByteCount(s ?? "");

    partial void OnValueChanged(string value)
    {
        var len = Utf8Length(value);
        CountText = string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldBytes, len, MaxLength);
        Error = len < MinLength
            ? (MinLength == 1 ? AppsStrings.FieldRequired : string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldTooShort, MinLength))
            : len > MaxLength ? string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldTooLong, MaxLength) : null;
        RaiseChanged();
    }

    public override JsonNode ToJson() => JsonValue.Create(Value ?? "");
    public override void Load(JsonNode? value) => Value = SettingsForm.Str(value) ?? Default;
    public override void ResetToDefault() => Value = Default;
}

public sealed record EnumOption(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class EnumField : SettingField
{
    public EnumField(IReadOnlyList<EnumOption> options, string? defaultValue)
    {
        Options = options;
        Default = options.FirstOrDefault(o => o.Value == defaultValue) ?? options.FirstOrDefault();
        Selected = Default;
        if (options.Count == 0) Error = AppsStrings.FieldNoOptions;
    }

    public IReadOnlyList<EnumOption> Options { get; }
    public EnumOption? Default { get; }
    [ObservableProperty] public partial EnumOption? Selected { get; set; }

    partial void OnSelectedChanged(EnumOption? value) => RaiseChanged();
    public override JsonNode? ToJson() => Selected is null ? null : JsonValue.Create(Selected.Value);
    public override void Load(JsonNode? value)
    {
        var s = SettingsForm.Str(value);
        Selected = Options.FirstOrDefault(o => o.Value == s) ?? Default;
    }
    public override void ResetToDefault() => Selected = Default;
}

public sealed record ColorPreset(string Hex, IBrush Brush);

public sealed partial class ColorField : SettingField
{
    private static readonly Regex Hex = new("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<ColorPreset> Presets { get; } =
        new[] { "#FFFFFF", "#FF5C16", "#FC1100", "#FFB000", "#FFE600", "#00AC34", "#00C8B4", "#1E90FF", "#3D5AFE", "#8A2BE2", "#FF4FA3", "#808080" }
            .Select(h => new ColorPreset(h, new ImmutableSolidColorBrush(Color.Parse(h)))).ToArray();

    public ColorField(string defaultValue)
    {
        Default = IsValid(defaultValue) ? defaultValue.ToUpperInvariant() : "#FFFFFF";
        Text = Default;
    }

    public string Default { get; }
    [ObservableProperty] public partial string Text { get; set; }
    [ObservableProperty] public partial IBrush Swatch { get; private set; } = new ImmutableSolidColorBrush(Colors.White);

    public static bool IsValid(string? s) => s is not null && Hex.IsMatch(s.Trim());

    partial void OnTextChanged(string value)
    {
        var ok = IsValid(value);
        Error = ok ? null : AppsStrings.FieldColorFormat;
        if (ok)
        {
            var t = value.Trim();
            var rgb = Convert.ToUInt32(t[1..7], 16);
            var a = t.Length == 9 ? Convert.ToByte(t[7..9], 16) : (byte)0xFF;
            Swatch = new ImmutableSolidColorBrush(Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
        RaiseChanged();
    }

    [RelayCommand] private void Pick(string hex) => Text = hex;

    public override JsonNode ToJson() => JsonValue.Create(IsValid(Text) ? Text.Trim().ToUpperInvariant() : Default);
    public override void Load(JsonNode? value)
    {
        var s = SettingsForm.Str(value);
        Text = IsValid(s) ? s!.Trim().ToUpperInvariant() : Default;
    }
    public override void ResetToDefault() => Text = Default;
}

public sealed partial class TimeField : SettingField
{
    private static readonly Regex Pattern = new("^([01][0-9]|2[0-3]):[0-5][0-9](:[0-5][0-9])?$", RegexOptions.CultureInvariant);

    public TimeField(string defaultValue)
    {
        Default = IsValid(defaultValue) ? defaultValue : "00:00";
        Text = Default;
    }

    public string Default { get; }
    public bool WithSeconds => Default.Length > 5;
    public string Placeholder => WithSeconds ? "HH:MM:SS" : "HH:MM";
    [ObservableProperty] public partial string Text { get; set; }

    public static bool IsValid(string? s) => s is not null && Pattern.IsMatch(s.Trim());

    partial void OnTextChanged(string value)
    {
        Error = IsValid(value) ? null : AppsStrings.FieldTimeFormat;
        RaiseChanged();
    }

    public override JsonNode ToJson() => JsonValue.Create(IsValid(Text) ? Text.Trim() : Default);
    public override void Load(JsonNode? value)
    {
        var s = SettingsForm.Str(value);
        Text = IsValid(s) ? s!.Trim() : Default;
    }
    public override void ResetToDefault() => Text = Default;
}

public sealed record GeoValue(string Mode, string Name, double? Lat, double? Lon)
{
    public static GeoValue? From(JsonNode? n) => n is JsonObject o && SettingsForm.Str(o["mode"]) is ("auto" or "fixed") and var mode
        ? new GeoValue(mode, SettingsForm.Str(o["name"]) ?? "", SettingsForm.Num(o["lat"]), SettingsForm.Num(o["lon"]))
        : null;
}

public sealed partial class GeolocationField : SettingField
{
    public const string AutoName = "Auto";
    public const int NameMaxLength = 128;

    public GeolocationField(GeoValue defaultValue)
    {
        Default = defaultValue;
        Apply(defaultValue);
    }

    public GeoValue Default { get; }

    [ObservableProperty] public partial bool IsAuto { get; set; }
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string LatText { get; set; } = "";
    [ObservableProperty] public partial string LonText { get; set; } = "";
    [ObservableProperty] public partial string? NameError { get; private set; }
    [ObservableProperty] public partial string? LatError { get; private set; }
    [ObservableProperty] public partial string? LonError { get; private set; }

    public bool IsFixed => !IsAuto;

    partial void OnIsAutoChanged(bool value)
    {
        OnPropertyChanged(nameof(IsFixed));
        if (value && string.IsNullOrWhiteSpace(Name))
            Name = Default.Mode == "auto" && Default.Name.Length > 0 ? Default.Name : AutoName;
        Validate();
    }

    partial void OnNameChanged(string value) => Validate();
    partial void OnLatTextChanged(string value) => Validate();
    partial void OnLonTextChanged(string value) => Validate();

    public double? Lat => ParseCoord(LatText);
    public double? Lon => ParseCoord(LonText);

    private static double? ParseCoord(string s) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

    private void Validate()
    {
        var bytes = StringField.Utf8Length(Name);
        NameError = bytes == 0 ? AppsStrings.FieldRequired
            : bytes > NameMaxLength ? string.Format(CultureInfo.CurrentCulture, AppsStrings.FieldTooLong, NameMaxLength) : null;
        LatError = IsAuto ? null : Lat is { } la && la is >= -90 and <= 90 ? null : AppsStrings.FieldLatitude;
        LonError = IsAuto ? null : Lon is { } lo && lo is >= -180 and <= 180 ? null : AppsStrings.FieldLongitude;
        Error = NameError ?? LatError ?? LonError;
        RaiseChanged();
    }

    private void Apply(GeoValue v)
    {
        Name = v.Name;
        LatText = v.Lat?.ToString("0.######", CultureInfo.InvariantCulture) ?? "";
        LonText = v.Lon?.ToString("0.######", CultureInfo.InvariantCulture) ?? "";
        IsAuto = v.Mode != "fixed";
        Validate();
    }

    public override JsonNode ToJson()
    {
        var o = new JsonObject { ["mode"] = IsAuto ? "auto" : "fixed", ["name"] = Name };
        if (!IsAuto)
        {
            o["lat"] = Lat ?? 0;
            o["lon"] = Lon ?? 0;
        }
        return o;
    }

    public override void Load(JsonNode? value) => Apply(GeoValue.From(value) ?? Default);
    public override void ResetToDefault() => Apply(Default);
}

public sealed class GroupField : SettingField
{
    public GroupField(IReadOnlyList<SettingField> children) => Children = new ReadOnlyCollection<SettingField>(children.ToList());

    public IReadOnlyList<SettingField> Children { get; }

    public override JsonNode ToJson()
    {
        var o = new JsonObject();
        foreach (var c in Children) o[c.Key] = c.ToJson();
        return o;
    }

    public override void Load(JsonNode? value)
    {
        var o = value as JsonObject;
        foreach (var c in Children) c.Load(o?[c.Key]);
    }

    public override void ResetToDefault()
    {
        foreach (var c in Children) c.ResetToDefault();
    }
}

/// <summary>A type this app does not know: shown read only, the stored value is sent back unchanged.</summary>
public sealed class UnsupportedField(string type, JsonNode? defaultValue) : SettingField
{
    private JsonNode? _value = defaultValue?.DeepClone();

    public string Type { get; } = type;
    public string ValueText => _value?.ToJsonString() ?? "null";

    public override JsonNode? ToJson() => _value?.DeepClone();
    public override void Load(JsonNode? value)
    {
        _value = (value ?? defaultValue)?.DeepClone();
        OnPropertyChanged(nameof(ValueText));
    }
    public override void ResetToDefault() => Load(null);
}
