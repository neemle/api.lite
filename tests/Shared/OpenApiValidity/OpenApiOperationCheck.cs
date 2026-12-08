using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiOperationCheck
{
    public static readonly IReadOnlyList<string> Methods =
        ["get", "put", "post", "delete", "options", "head", "patch", "trace"];

    public static void Run(JsonElement root, List<OpenApiFinding> findings)
    {
        var schemes = OpenApiSchemeTable.Read(root);
        if (OpenApiJson.TryMember(root, "security", out var security))
            OpenApiRequirementCheck.Run(
                security, OpenApiJsonPath.Member(OpenApiJsonPath.Root, "security"), schemes, findings);
        OpenApiResponseCheck.Components(root, findings);
        if (!OpenApiJson.TryObject(root, "paths", out var paths)) return;
        var pathsPath = OpenApiJsonPath.Member(OpenApiJsonPath.Root, "paths");
        foreach (var item in paths.EnumerateObject().Where(i => i.Value.ValueKind == JsonValueKind.Object))
            PathItem(item.Value, OpenApiJsonPath.Member(pathsPath, item.Name), schemes, findings);
    }

    private static void PathItem(
        JsonElement item, string path, IReadOnlyDictionary<string, string> schemes, List<OpenApiFinding> findings)
    {
        foreach (var method in Methods)
        {
            if (!OpenApiJson.TryObject(item, method, out var operation)) continue;
            var operationPath = OpenApiJsonPath.Member(path, method);
            OpenApiResponseCheck.Operation(operation, operationPath, findings);
            if (OpenApiJson.TryMember(operation, "security", out var security))
                OpenApiRequirementCheck.Run(
                    security, OpenApiJsonPath.Member(operationPath, "security"), schemes, findings);
        }
    }
}
