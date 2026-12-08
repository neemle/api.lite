using System.Text.Json;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static partial class OpenApiComponentKeyCheck
{
    private static readonly string[] Maps =
    [
        "schemas", "responses", "parameters", "examples", "requestBodies", "headers", "securitySchemes", "links",
        "callbacks",
    ];

    [GeneratedRegex(@"^[a-zA-Z0-9\.\-_]+\z")]
    private static partial Regex Allowed();

    public static void Run(JsonElement root, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryObject(root, "components", out var components)) return;
        var path = OpenApiJsonPath.Member(OpenApiJsonPath.Root, "components");
        foreach (var map in Maps)
        {
            if (!OpenApiJson.TryObject(components, map, out var members)) continue;
            var mapPath = OpenApiJsonPath.Member(path, map);
            foreach (var member in members.EnumerateObject().Where(m => !Allowed().IsMatch(m.Name)))
                findings.Add(new(OpenApiRules.ComponentKey, OpenApiJsonPath.Member(mapPath, member.Name),
                    "the key '" + member.Name + "' does not match ^[a-zA-Z0-9\\.\\-_]+$"));
        }
    }
}
