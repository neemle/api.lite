using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiTransitionalAliasTests
{
    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] [APIL-133 AC5] [APIL-160 AC3] the transitional alias is rewritten to "
                        + "the alternatives of the REST list until those gates delete it")]
    public void The_alias_is_rewritten()
    {
        static string Fragment(string security) => string.Join(
            ",", Operation("/a", security), Operation("/b", security, "post"), Operation("/c", security, "delete"));

        var result = SecuritySubstitution.Apply(Fragment(Alias), [Bearer("a"), Bearer("b"), Bearer("c")]);

        Assert.Equal(Fragment("""[{"a":[]},{"b":[]},{"c":[]}]"""), result);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC9] [APIL-133 AC5] [APIL-160 AC3] the transitional alias, to be deleted "
                        + "by those gates, is the security value the generator emits today")]
    public void The_alias_is_what_the_generator_emits()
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
        var served = SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run));

        Assert.Equal(Alias, SecurityMarker.TransitionalBearerAlias);
        Assert.Contains("\"security\":" + SecurityMarker.TransitionalBearerAlias, served, StringComparison.Ordinal);
    }
}
