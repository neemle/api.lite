using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiRequirementCheck
{
    private static readonly string[] ScopelessTypes = ["http", "apiKey"];

    public static void Run(
        JsonElement security, string path, IReadOnlyDictionary<string, string> schemes, List<OpenApiFinding> findings)
    {
        if (security.ValueKind != JsonValueKind.Array)
        {
            findings.Add(new(OpenApiRules.RequirementShape, path, "security must be an array of requirement objects"));
            return;
        }
        var index = 0;
        foreach (var requirement in security.EnumerateArray())
            One(requirement, OpenApiJsonPath.Index(path, index++), schemes, findings);
    }

    private static void One(
        JsonElement requirement, string path,
        IReadOnlyDictionary<string, string> schemes, List<OpenApiFinding> findings)
    {
        if (requirement.ValueKind != JsonValueKind.Object)
        {
            findings.Add(new(OpenApiRules.RequirementShape, path, "a security requirement must be an object"));
            return;
        }
        foreach (var entry in requirement.EnumerateObject())
            Entry(entry, OpenApiJsonPath.Member(path, entry.Name), schemes, findings);
    }

    private static void Entry(
        JsonProperty entry, string path, IReadOnlyDictionary<string, string> schemes, List<OpenApiFinding> findings)
    {
        if (!schemes.TryGetValue(entry.Name, out var type))
            findings.Add(new(OpenApiRules.UndeclaredScheme, path,
                "security scheme '" + entry.Name + "' is not declared under components.securitySchemes"));
        else if (entry.Value.ValueKind != JsonValueKind.Array
                 || entry.Value.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.String))
            findings.Add(new(OpenApiRules.RequirementShape, path, "the scope list must be an array of strings"));
        else if (ScopelessTypes.Contains(type) && entry.Value.GetArrayLength() > 0)
            findings.Add(new(OpenApiRules.ScopeNotEmpty, path,
                "a '" + type + "' scheme takes no scopes, the array must be empty"));
    }
}
