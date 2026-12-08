using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiSchemeTable
{
    public static IReadOnlyDictionary<string, string> Read(JsonElement root)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!OpenApiJson.TryObject(root, "components", out var components)
            || !OpenApiJson.TryObject(components, "securitySchemes", out var schemes))
            return table;
        foreach (var scheme in schemes.EnumerateObject())
            table[scheme.Name] = OpenApiJson.TryText(scheme.Value, "type", out var type) ? type : "";
        return table;
    }
}
