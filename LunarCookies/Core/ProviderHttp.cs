using System.Globalization;
using System.Text.Json;

namespace LunarCookies.Core;

/// <summary>
/// Shared HTTP/JSON helpers for the Localts and RaveAlts provider clients.
/// Mirrors the CookieIAS provider helpers so both APIs parse the same payloads.
/// </summary>
public static class ProviderHttp
{
    public const int TimeoutMs = 15000;

    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 CookieIAS/3.5.4";

    public static string NormalizeBaseUrl(string? baseUrl, string defaultUrl)
    {
        string normalized = !string.IsNullOrWhiteSpace(baseUrl) ? baseUrl.Trim() : defaultUrl;
        while (normalized.EndsWith('/'))
            normalized = normalized[..^1];
        return normalized;
    }

    public static string JoinLines(IEnumerable<string>? lines)
    {
        if (lines == null)
            return "";
        return string.Join("\n", lines.Where(line => line != null));
    }

    public static string? OptString(JsonElement obj, string key, string? def = null)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out JsonElement elem))
            return def;
        return elem.ValueKind switch
        {
            JsonValueKind.String => elem.GetString(),
            JsonValueKind.Number => elem.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => def
        };
    }

    public static string? OptNullableString(JsonElement obj, string key) => OptString(obj, key, null);

    public static long OptLong(JsonElement obj, string key, long def)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out JsonElement elem))
            return def;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt64(out long value))
            return value;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double number)
            && !double.IsNaN(number) && !double.IsInfinity(number))
            return (long)number;
        if (elem.ValueKind == JsonValueKind.String
            && long.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return value;
        if (elem.ValueKind == JsonValueKind.String
            && double.TryParse(elem.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && !double.IsNaN(number) && !double.IsInfinity(number))
            return (long)number;
        return def;
    }

    public static int OptInt(JsonElement obj, string key, int def)
    {
        long value = OptLong(obj, key, def);
        if (value > int.MaxValue) return int.MaxValue;
        if (value < int.MinValue) return int.MinValue;
        return (int)value;
    }

    public static int? OptNullableInt(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out JsonElement elem)
            || elem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out int value))
            return value;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double number)
            && !double.IsNaN(number) && !double.IsInfinity(number))
            return (int)number;
        if (elem.ValueKind == JsonValueKind.String
            && int.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return value;
        return null;
    }

    public static double OptDouble(JsonElement obj, string key, double def)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out JsonElement elem))
            return def;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double value))
            return value;
        if (elem.ValueKind == JsonValueKind.String
            && double.TryParse(elem.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return value;
        return def;
    }

    public static bool OptBoolean(JsonElement obj, string key, bool def)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out JsonElement elem))
            return def;
        return elem.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(elem.GetString(), out bool value) => value,
            JsonValueKind.Number when elem.TryGetDouble(out double number) && !double.IsNaN(number) => number != 0,
            _ => def
        };
    }

    internal static bool TryReadInt(JsonElement elem, out int value)
    {
        value = 0;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out value))
            return true;
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out double number)
            && !double.IsNaN(number) && !double.IsInfinity(number))
        {
            value = (int)number;
            return true;
        }
        if (elem.ValueKind == JsonValueKind.String
            && int.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;
        return false;
    }
}
