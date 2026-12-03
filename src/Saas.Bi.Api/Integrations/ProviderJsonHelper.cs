using System.Globalization;
using System.Text.Json;
using Saas.Bi.Api.Composition;

namespace Saas.Bi.Api.Integrations;

internal static class ProviderJsonHelper
{
    public static bool HasUniquePropertyNames(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                return false;
            }
        }

        return true;
    }

    public static bool TryReadRequiredString(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var candidate = prop.GetString();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    public static bool TryReadNullableString(JsonElement element, string name, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var candidate = prop.GetString();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    public static bool TryReadRequiredGuid(JsonElement element, string name, out Guid value)
    {
        value = Guid.Empty;
        return element.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out value)
            && value != Guid.Empty;
    }

    public static bool TryReadNullableGuid(JsonElement element, string name, out Guid? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out var parsed)
            && parsed != Guid.Empty)
        {
            value = parsed;
            return true;
        }

        return false;
    }

    public static bool TryReadRequiredBool(JsonElement element, string name, out bool value)
    {
        value = false;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (prop.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }

        return false;
    }

    public static bool TryReadNonNegativeInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt64(out value)
            && value >= 0;
    }

    public static bool TryReadNonNegativeDecimal(JsonElement element, string name, out decimal value)
    {
        value = 0m;
        return element.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDecimal(out value)
            && value >= 0m;
    }

    public static bool TryReadNullableInt32(JsonElement element, string name, out int? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    public static bool TryReadNullableDateOnly(JsonElement element, string name, out DateOnly? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (prop.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(
                prop.GetString(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    public static bool TryReadStrictGmt6Timestamp(JsonElement element, string name, out string value) =>
        TryReadRequiredString(element, name, out value)
        && Gmt6Clock.TryParseStrictGmt6Timestamp(value, out _);
}
