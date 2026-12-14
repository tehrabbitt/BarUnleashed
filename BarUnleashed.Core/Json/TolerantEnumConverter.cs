// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BarUnleashed.Core.Json;

/// <summary>
/// String enum converter that maps unknown wire values to the enum's zero value instead of failing.
/// </summary>
public abstract class TolerantEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    private readonly Dictionary<string, TEnum> _read = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TEnum, string> _write = new();

    protected TolerantEnumConverter(params (TEnum Value, string Wire)[] map)
    {
        foreach (var (value, wire) in map)
        {
            _read.TryAdd(wire, value);
            _write.TryAdd(value, wire);
        }
    }

    public TEnum FromWire(string? wire) =>
        wire is not null && _read.TryGetValue(wire.Trim(), out var v) ? v : default;

    public string ToWire(TEnum value) =>
        _write.TryGetValue(value, out var s)
            ? s
            : throw new ArgumentOutOfRangeException(nameof(value), value, $"{typeof(TEnum).Name}.{value} has no wire representation.");

    public bool TryToWire(TEnum value, out string wire) => _write.TryGetValue(value, out wire!);

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return FromWire(reader.GetString());
        reader.Skip();
        return default;
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ToWire(value));
}
