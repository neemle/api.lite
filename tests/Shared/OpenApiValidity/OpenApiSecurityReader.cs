using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiSecurityReader
{
    public static IReadOnlyList<OpenApiSecurityRequirement> Read(JsonElement security) =>
        security.ValueKind != JsonValueKind.Array
            ? []
            : [.. security.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).Select(One)];

    private static OpenApiSecurityRequirement One(JsonElement requirement) =>
        new(requirement.EnumerateObject().ToDictionary(p => p.Name, p => Scopes(p.Value), StringComparer.Ordinal));

    private static IReadOnlyList<string> Scopes(JsonElement scopes) =>
        scopes.ValueKind != JsonValueKind.Array
            ? []
            : [.. scopes.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!)];
}
