using System.Reflection;

namespace Neemle.ApiLite.Tests;

// The OpenAPI document MapApiLite() would serve for one generated assembly, assembled from the fragments its OpenApi
// class carries, so a test can read what a client is told without starting a host.
internal static class SecOpenApi
{
    internal static string Document(Assembly generated)
    {
        var options = new ApiLiteOptions();
        options.Auth.SeedLegacy();
        return ApiLiteExtensions.OpenApiDocument(options, [Module(generated)]);
    }

    internal static ApiLiteModule Module(Assembly generated) => new(
        generated.GetName().Name!, _ => { }, Fragment(generated, "Paths"), Fragment(generated, "Schemas"));

    internal static string Fragment(Assembly generated, string name)
    {
        var openApi = generated.GetTypes().Single(t => t.Namespace == "Neemle.ApiLite.Generated"
            && t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        return (string)openApi.GetField(name)!.GetRawConstantValue()!;
    }
}
