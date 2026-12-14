// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BarUnleashed.Automation.Hooks;

/// <summary>Values a template can read: the JSON payload, request headers (lower case) and the hook name.</summary>
public sealed class TemplateContext(JsonNode? payload, IReadOnlyDictionary<string, string>? headers = null, string? hookName = null)
{
    public JsonNode? Payload { get; } = payload;
    public IReadOnlyDictionary<string, string> Headers { get; } = headers ?? new Dictionary<string, string>();
    public string HookName { get; } = hookName ?? "";

    /// <summary>Resolves "a.b[0].c", "$headers.name" or "$hook". Returns null when absent.</summary>
    public JsonNode? Resolve(string path, out string? scalar)
    {
        scalar = null;
        path = path.Trim();
        if (path == "$hook") { scalar = HookName; return null; }
        if (path.StartsWith("$headers.", StringComparison.Ordinal))
        {
            Headers.TryGetValue(path["$headers.".Length..].ToLowerInvariant(), out scalar);
            return null;
        }
        var node = Payload;
        var i = 0;
        while (node is not null && i < path.Length)
        {
            if (path[i] == '.') { i++; continue; }
            if (path[i] == '[')
            {
                var close = path.IndexOf(']', i);
                if (close < 0) return null;
                var inner = path[(i + 1)..close].Trim();
                i = close + 1;
                if (inner.Length >= 2 && (inner[0] == '\'' || inner[0] == '"'))
                    node = node is JsonObject o1 && o1.TryGetPropertyValue(inner[1..^1], out var v1) ? v1 : null;
                else if (int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) && node is JsonArray arr)
                    node = idx >= 0 && idx < arr.Count ? arr[idx] : idx < 0 && -idx <= arr.Count ? arr[arr.Count + idx] : null;
                else return null;
                continue;
            }
            var end = i;
            while (end < path.Length && path[end] != '.' && path[end] != '[') end++;
            var key = path[i..end];
            i = end;
            node = node is JsonObject obj && obj.TryGetPropertyValue(key, out var v) ? v : null;
        }
        return node;
    }

    public string? ResolveString(string path)
    {
        var node = Resolve(path, out var scalar);
        if (scalar is not null) return scalar;
        return NodeToString(node);
    }

    public static string? NodeToString(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue v)
        {
            return v.GetValueKind() switch
            {
                JsonValueKind.String => v.GetValue<string>(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => v.ToJsonString(),
            };
        }
        return null;
    }
}

/// <summary>
/// Minimal "{{path}}" templates. A placeholder may list fallbacks ("{{a||b}}") and filters
/// ("{{a|upper}}", "|lower", "|short", "|first_line", "|count", "|refname", "|truncate:20", "|default:text").
/// </summary>
public static class JsonTemplate
{
    private const int MaxOutput = 1024;

    public static string Render(string? template, TemplateContext ctx)
    {
        if (string.IsNullOrEmpty(template)) return "";
        var sb = new StringBuilder();
        var i = 0;
        while (i < template.Length && sb.Length < MaxOutput)
        {
            var open = template.IndexOf("{{", i, StringComparison.Ordinal);
            if (open < 0) { sb.Append(template, i, template.Length - i); break; }
            sb.Append(template, i, open - i);
            var close = template.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0) { sb.Append(template, open, template.Length - open); break; }
            sb.Append(Evaluate(template[(open + 2)..close], ctx));
            i = close + 2;
        }
        return sb.Length > MaxOutput ? sb.ToString(0, MaxOutput) : sb.ToString();
    }

    /// <summary>True when every placeholder in the template resolved to a non-empty value.</summary>
    public static bool AllResolved(string? template, TemplateContext ctx)
    {
        if (string.IsNullOrEmpty(template)) return true;
        var i = 0;
        while (true)
        {
            var open = template.IndexOf("{{", i, StringComparison.Ordinal);
            if (open < 0) return true;
            var close = template.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0) return true;
            if (string.IsNullOrEmpty(Evaluate(template[(open + 2)..close], ctx))) return false;
            i = close + 2;
        }
    }

    public static string Evaluate(string expression, TemplateContext ctx)
    {
        var parts = SplitFilters(expression);
        var alternatives = parts[0].Split("||", StringSplitOptions.TrimEntries);
        JsonNode? node = null;
        string? value = null;
        var countMode = parts.Skip(1).Any(f => f.Trim() == "count");
        foreach (var alt in alternatives)
        {
            if (alt.Length == 0) continue;
            if (alt[0] == '\'' && alt.Length >= 2 && alt[^1] == '\'') { value = alt[1..^1]; break; }
            node = ctx.Resolve(alt, out var scalar);
            value = scalar ?? JsonTemplateNodes.ToText(node, countMode);
            if (!string.IsNullOrEmpty(value)) break;
        }
        value ??= "";
        foreach (var raw in parts.Skip(1))
        {
            var f = raw.Trim();
            var colon = f.IndexOf(':');
            var name = colon < 0 ? f : f[..colon];
            var arg = colon < 0 ? "" : f[(colon + 1)..];
            value = name switch
            {
                "upper" => value.ToUpperInvariant(),
                "lower" => value.ToLowerInvariant(),
                "short" => value.Length > 7 ? value[..7] : value,
                "first_line" => value.Split('\n', 2)[0].TrimEnd('\r'),
                "count" => node is JsonArray a ? a.Count.ToString(CultureInfo.InvariantCulture) : value,
                "refname" => value.StartsWith("refs/heads/", StringComparison.Ordinal) ? value[11..]
                    : value.StartsWith("refs/tags/", StringComparison.Ordinal) ? value[10..] : value,
                "truncate" => int.TryParse(arg, out var n) && n > 0 && value.Length > n ? value[..n] : value,
                "default" => value.Length == 0 ? arg : value,
                _ => value,
            };
        }
        return value;
    }

    private static List<string> SplitFilters(string expr)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < expr.Length; i++)
        {
            if (expr[i] != '|') continue;
            if (i + 1 < expr.Length && expr[i + 1] == '|') { i++; continue; }
            if (i > 0 && expr[i - 1] == '|') continue;
            parts.Add(expr[start..i]);
            start = i + 1;
        }
        parts.Add(expr[start..]);
        return parts;
    }
}

internal static class JsonTemplateNodes
{
    public static string? ToText(JsonNode? node, bool countMode)
    {
        if (node is JsonArray arr) return countMode ? arr.Count.ToString(CultureInfo.InvariantCulture) : null;
        return TemplateContext.NodeToString(node);
    }
}
