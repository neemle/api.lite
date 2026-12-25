using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiTransitionalAliasTests
{
    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] [APIL-133 AC5] [APIL-160 AC3] the deleted transitional alias is "
                        + "not rewritten")]
    public void The_alias_is_not_rewritten()
    {
        static string Fragment(string security) => string.Join(
            ",", Operation("/a", security), Operation("/b", security, "post"), Operation("/c", security, "delete"));

        var marked = "," + Operation("/d", Marker);

        var result = SecuritySubstitution.Apply(Fragment(Alias) + marked, [Bearer("a"), Bearer("b"), Bearer("c")]);

        Assert.Equal(Fragment(Alias) + "," + Operation("/d", """[{"a":[]},{"b":[]},{"c":[]}]"""), result);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC9] [APIL-133 AC5] [APIL-160 AC3] the generator emits the sentinel "
                        + "and never the deleted alias")]
    public void The_generator_emits_the_sentinel()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace AliasGen;

            [ApiController("alias")]
            public sealed class AliasController
            {
                [Authorize] [Get("one")] public Task<IResult> One() => Task.FromResult(Results.Ok());
            }
            """;

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("AliasGen", source, GeneratorCompileHarness.PlatformReferences()),
            new OpenApiGenerator());
        var emitted = SecOpenApi.Fragment(GeneratorCompileHarness.EmitAndLoad(run), "Paths");

        Assert.Contains("\"security\":" + SecurityMarker.Sentinel, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(Alias, emitted, StringComparison.Ordinal);
    }
}
