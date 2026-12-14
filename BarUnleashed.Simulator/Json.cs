// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BarUnleashed.Simulator;

public static class Json
{
    public static string? Str(JsonNode? n) =>
        n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    public static bool TryLong(JsonNode? n, out long value)
    {
        value = 0;
        if (n is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return false;
        if (v.TryGetValue(out long l)) { value = l; return true; }
        if (v.TryGetValue(out JsonElement e) && e.TryGetInt64(out l)) { value = l; return true; }
        if (v.TryGetValue(out int i)) { value = i; return true; }
        return false;
    }

    public static bool TryBool(JsonNode? n, out bool value)
    {
        value = false;
        if (n is not JsonValue v) return false;
        var k = v.GetValueKind();
        if (k == JsonValueKind.True) { value = true; return true; }
        if (k == JsonValueKind.False) { value = false; return true; }
        return false;
    }

    public static JsonNode? TryParse(byte[] body)
    {
        if (body.Length == 0) return null;
        try
        {
            return JsonNode.Parse(body, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = false });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Serialize(JsonNode node) => node.ToJsonString();
}
