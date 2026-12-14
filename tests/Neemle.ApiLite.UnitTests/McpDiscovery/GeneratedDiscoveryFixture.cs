using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class GeneratedDiscoveryFixture
{
    internal const string Zulu = """
        [ApiController("aardvark")]
        public sealed class AardvarkController
        {
            [McpTool("zulu.read", Description = "zulu read", Mask = "gone", View = typeof(Shown))]
            [Get("{id}")]
            public Task<Outcome<string>> Read(string id) => Task.FromResult(Outcome<string>.Ok(id));
        }
        """;

    internal const string Alpha = """
        [ApiController("zebra")]
        public sealed class ZebraController
        {
            [McpTool("alpha.read", Description = "alpha read", Mask = "gone", View = typeof(Shown))]
            [Get("{id}")]
            public Task<Outcome<string>> Read(string id) => Task.FromResult(Outcome<string>.Ok(id));
        }
        """;

    internal const string AlphaWithOneMore = """
        [ApiController("zebra")]
        public sealed class ZebraController
        {
            [McpTool("alpha.read", Description = "alpha read", Mask = "gone", View = typeof(Shown))]
            [Get("{id}")]
            public Task<Outcome<string>> Read(string id) => Task.FromResult(Outcome<string>.Ok(id));

            [McpTool("alpha.count", Description = "alpha count", Mask = "gone", View = typeof(Shown))]
            [Get("count/{id}")]
            public Task<Outcome<string>> Count(string id) => Task.FromResult(Outcome<string>.Ok(id));
        }
        """;

    private const string Head = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Discovered;

        public static class Shown
        {
            public static string Render(string value) => value;
        }

        [McpToolHost]
        public partial class DiscoveredHost : McpHost;

        """;

    internal static ApiLiteMcpHostRegistration Build(params string[] controllers)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Discovered", Head + string.Join("\n\n", controllers), GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator(),
            new JsonCodecGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        ApiLiteMcpHostRegistration? registration = null;
        McpWiringProbe.Isolated(() =>
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            registration = Assert.Single(ApiLiteRegistry.McpHosts);
        });
        return registration!;
    }
}
