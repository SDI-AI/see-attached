using System.Globalization;
using System.Text.Json;
using ReportCreator.Model;

namespace ReportCreator.Compile;

static class ParameterValues
{
    public static bool TryGet(ReportDefinition definition, JsonElement supplied, string name, out JsonElement value)
    {
        value = default;
        var parameter = definition.Parameters?.FirstOrDefault(item => item.Name == name);
        if (parameter is null || !Enum.IsDefined(parameter.Kind))
            return false;

        if (supplied.ValueKind == JsonValueKind.Object
            && supplied.TryGetProperty(name, out var given)
            && given.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
            return TryBind(parameter.Kind, given, out var bound) && Write(bound, out value);

        if (string.IsNullOrWhiteSpace(parameter.Default))
            return false;

        return TryBind(parameter.Kind, JsonSerializer.SerializeToElement(parameter.Default), out var fallback)
            && Write(fallback, out value);
    }

    internal static bool TryBind(ParameterKind kind, JsonElement given, out object? value)
    {
        value = null;
        switch (kind)
        {
            case ParameterKind.String:
                if (given.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null or JsonValueKind.Undefined)
                    return false;
                value = given.ValueKind == JsonValueKind.String ? given.GetString() ?? "" : given.ToString();
                return true;
            case ParameterKind.Number:
            case ParameterKind.Decimal:
                if (DataValues.AsDecimal(given) is not decimal number)
                    return false;
                value = number;
                return true;
            case ParameterKind.Int:
                if (!TryInt(given, out var integer))
                    return false;
                value = integer;
                return true;
            case ParameterKind.Date:
                if (given.ValueKind != JsonValueKind.String
                    || !DateTime.TryParse(given.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                    return false;
                value = date;
                return true;
            case ParameterKind.Bool:
                if (given.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    value = given.ValueKind == JsonValueKind.True;
                    return true;
                }

                if (given.ValueKind == JsonValueKind.String)
                {
                    var flag = given.GetString();
                    if (flag is not null && (flag.Equals("true", StringComparison.OrdinalIgnoreCase) || flag.Equals("false", StringComparison.OrdinalIgnoreCase)))
                    {
                        value = flag.Equals("true", StringComparison.OrdinalIgnoreCase);
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static bool TryInt(JsonElement given, out int integer)
    {
        if (given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out integer))
            return true;
        if (given.ValueKind == JsonValueKind.String
            && int.TryParse(given.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out integer))
            return true;
        integer = 0;
        return false;
    }

    private static bool Write(object? bound, out JsonElement value)
    {
        switch (bound)
        {
            case string text:
                value = JsonSerializer.SerializeToElement(text);
                return true;
            case int integer:
                value = JsonSerializer.SerializeToElement(integer);
                return true;
            case decimal number:
                value = JsonSerializer.SerializeToElement(number);
                return true;
            case bool flag:
                value = JsonSerializer.SerializeToElement(flag);
                return true;
            case DateTime date:
                var written = date.TimeOfDay == TimeSpan.Zero
                    ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                value = JsonSerializer.SerializeToElement(written);
                return true;
            default:
                value = default;
                return false;
        }
    }
}
