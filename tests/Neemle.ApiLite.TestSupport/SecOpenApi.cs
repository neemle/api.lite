using System.Reflection;

namespace Neemle.ApiLite.Tests;

// The OpenAPI document MapApiLite() would serve for one generated assembly, assembled from the fragments its OpenApi
// class carries, so a test can read what a client is told without starting a host.
internal static class SecOpenApi
{
    internal static string Document(Assembly generated)
    {
        var openApi = generated.GetTypes().Single(t => t.Namespace == "Neemle.ApiLite.Generated"
            && t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        string Const(string name) => (string)openApi.GetField(name)!.GetRawConstantValue()!;
        var module = new ApiLiteModule(generated.GetName().Name!, _ => { }, Const("Paths"), Const("Schemas"));
        return ApiLiteExtensions.OpenApiDocument(new ApiLiteOptions(), [module]);
    }
}
