using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiResponseCheck
{
    public static void Operation(JsonElement operation, string path, List<OpenApiFinding> findings)
    {
        var responsesPath = OpenApiJsonPath.Member(path, "responses");
        if (!OpenApiJson.TryObject(operation, "responses", out var responses))
        {
            findings.Add(new(OpenApiRules.ResponsesMissing, path, "an operation requires a responses object"));
            return;
        }
        if (responses.EnumerateObject().Count() == 0)
            findings.Add(new(OpenApiRules.ResponsesEmpty, responsesPath, "responses must hold at least one response"));
        foreach (var response in responses.EnumerateObject())
            One(response.Value, OpenApiJsonPath.Member(responsesPath, response.Name), findings);
    }

    public static void Components(JsonElement root, List<OpenApiFinding> findings)
    {
        if (!OpenApiJson.TryObject(root, "components", out var components)
            || !OpenApiJson.TryObject(components, "responses", out var responses))
            return;
        var path = OpenApiJsonPath.Member(OpenApiJsonPath.Member(OpenApiJsonPath.Root, "components"), "responses");
        foreach (var response in responses.EnumerateObject())
            One(response.Value, OpenApiJsonPath.Member(path, response.Name), findings);
    }

    private static void One(JsonElement response, string path, List<OpenApiFinding> findings)
    {
        if (OpenApiJson.IsReference(response)) return;
        if (!OpenApiJson.TryText(response, "description", out _))
            findings.Add(new(OpenApiRules.ResponseDescription, path, "a response requires a description"));
    }
}
