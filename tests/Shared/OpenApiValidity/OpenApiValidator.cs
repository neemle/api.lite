using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiValidator
{
    public static OpenApiValidation Validate(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            var broken = new OpenApiFinding(OpenApiRules.Syntax, OpenApiJsonPath.Root, "not JSON: " + e.Message);
            return new OpenApiValidation(default, [broken]);
        }
        using (document)
        {
            var root = document.RootElement.Clone();
            var findings = new List<OpenApiFinding>();
            OpenApiRootCheck.Run(root, findings);
            OpenApiSchemeCheck.Run(root, findings);
            OpenApiComponentKeyCheck.Run(root, findings);
            OpenApiOperationCheck.Run(root, findings);
            OpenApiRefCheck.Run(root, findings);
            return new OpenApiValidation(root, findings);
        }
    }
}
