using System.Globalization;

namespace Neemle.Api.Lite;

public static class ApiParamChecks
{
    public static bool InSet(string? value, string[] accepted)
    {
        if (value is null) return false;
        var v = value.Trim();
        foreach (var a in accepted)
            if (string.Equals(v, a, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static bool IsFormat(string? value, string format)
    {
        if (value is null) return false;
        return format switch
        {
            "uuid" => Guid.TryParse(value, out _),
            "date" => DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "date-time" => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _),
            _ => false,
        };
    }
}
