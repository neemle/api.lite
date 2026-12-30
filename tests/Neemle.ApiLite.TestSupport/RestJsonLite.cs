using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class RestJsonLite
{
    internal static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    internal static Assembly Build(string assemblyName, string source) =>
        Build(assemblyName, source, JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

    internal static Assembly Build(
        string assemblyName, string source, BuildProperties properties, params IIncrementalGenerator[] generators)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(assemblyName, source, GeneratorCompileHarness.PlatformReferences()),
            properties, generators);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    }

    internal static Task<EndpointRuntimeHarness.Captured> Post(Assembly assembly, string path, string json) =>
        Post(assembly, path, json, 2);

    internal static async Task<EndpointRuntimeHarness.Captured> Post(
        Assembly assembly, string path, string json, int endpoints)
    {
        await using var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, path, sp, endpoints);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }
}
