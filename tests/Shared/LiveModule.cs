using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed record LiveModule(ApiLiteModule Module, ApiLiteMcpHostRegistration Mcp, Assembly Assembly)
{
    internal static LiveModule Compile(string prefix, string source, BuildProperties? properties = null)
    {
        var name = prefix + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, references, uniqueName: false),
            properties ?? BuildProperties.None,
            new ApiGenerator(), new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
            new OpenApiGenerator(), new RegistrationGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        return RegistryAlone.Run((modules, hosts) =>
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            return new LiveModule(
                modules.Single(m => m.Assembly == name), hosts.Single(h => h.Assembly == name), assembly);
        });
    }

    internal void Map(WebApplication app) => RegistryAlone.Run((modules, hosts) =>
    {
        modules.Add(Module);
        hosts.Add(Mcp);
        return app.MapApiLite();
    });
}
