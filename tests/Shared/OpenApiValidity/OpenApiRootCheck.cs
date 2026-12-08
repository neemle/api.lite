using System.Text.RegularExpressions;
using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static partial class OpenApiRootCheck
{
    [GeneratedRegex(@"^3\.0\.[0-9]+\z")]
    private static partial Regex Version30();

    public static void Run(JsonElement root, List<OpenApiFinding> findings)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            findings.Add(new(OpenApiRules.RootField, OpenApiJsonPath.Root, "the document must be a JSON object"));
            return;
        }
        Openapi(root, findings);
        Info(root, findings);
        if (!OpenApiJson.TryObject(root, "paths", out _))
            findings.Add(new(OpenApiRules.PathsObject, OpenApiJsonPath.Root,
                "paths is required and must be an object"));
    }

    private static void Openapi(JsonElement root, List<OpenApiFinding> findings)
    {
        var path = OpenApiJsonPath.Member(OpenApiJsonPath.Root, "openapi");
        if (!OpenApiJson.TryText(root, "openapi", out var version))
            findings.Add(new(OpenApiRules.RootField, path, "openapi is required and must be a string"));
        else if (!Version30().IsMatch(version))
            findings.Add(new(OpenApiRules.RootField, path,
                "openapi must state a 3.0.x version, found '" + version + "'"));
    }

    private static void Info(JsonElement root, List<OpenApiFinding> findings)
    {
        var path = OpenApiJsonPath.Member(OpenApiJsonPath.Root, "info");
        if (!OpenApiJson.TryObject(root, "info", out var info))
        {
            findings.Add(new(OpenApiRules.InfoField, path, "info is required and must be an object"));
            return;
        }
        foreach (var field in new[] { "title", "version" })
            if (!OpenApiJson.TryText(info, field, out _))
                findings.Add(new(OpenApiRules.InfoField, OpenApiJsonPath.Member(path, field),
                    "info." + field + " is required and must be a string"));
    }
}
