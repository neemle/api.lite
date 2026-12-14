using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiSubstitutionTests
{
    private const string Three = """[{"a":[]},{"b":[]},{"c":[]}]""";

    private static readonly IAuthenticationProvider[] Providers = [Bearer("a"), Bearer("b"), Bearer("c")];

    private static string Apply(string paths) => SecuritySubstitution.Apply(paths, Providers);

    [Theory(DisplayName = "[UC-030] [APIL-131 AC5] the sentinel and the transitional alias are rewritten to the "
                          + "alternatives of the REST list, in every operation, and nothing else changes")]
    [InlineData(Marker)]
    [InlineData(Alias)]
    public void A_marker_is_rewritten(string marker)
    {
        static string Fragment(string security) => string.Join(
            ",",
            Operation("/é/{id}", security, "post", "\"summary\":\"naïve ☃\","),
            Operation("/open", null),
            Operation("/b", security, "delete"),
            "\"/c\":{\"get\":{\"security\":" + security + "},\"put\":{\"security\":" + security + "}}");

        Assert.Equal(Fragment(Three), Apply(Fragment(marker)));
    }

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC5] a security value that is not exactly a marker passes through "
                          + "as the same string")]
    [InlineData("""[{"bearer": []}]""")]
    [InlineData("""[{"bearer":["x"]}]""")]
    [InlineData("""[{"bearer":[]},{"a":[]}]""")]
    [InlineData("""[{"bearer":[],"a":[]}]""")]
    [InlineData("""[{"@apilite.rest":["x"]}]""")]
    [InlineData("[]")]
    public void Only_the_whole_value_matches(string security)
    {
        var paths = Operation("/a", security);

        Assert.Same(paths, Apply(paths));
    }

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC5] marker-looking text in a description, in a deeper security "
                          + "member or outside an operation is not rewritten")]
    [InlineData("""{"get":{"description":"\"security\":[{\"bearer\":[]}]"}}""")]
    [InlineData("""{"get":{"description":"[{\"@apilite.rest\":[]}]"}}""")]
    [InlineData("""{"get":{"requestBody":{"security":[{"bearer":[]}]}}}""")]
    [InlineData("""{"security":[{"bearer":[]}]}""")]
    [InlineData("""{"get":{"x-note":[{"security":[{"bearer":[]}]}]}}""")]
    public void Text_and_nested_members_are_left_alone(string item)
    {
        var paths = "\"/a\":" + item;

        Assert.Same(paths, Apply(paths));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC5] a description that spells the marker keeps its bytes while the "
                        + "operation beside it is rewritten")]
    public void A_description_survives_a_rewrite()
    {
        const string description = """ "description":"\"security\":[{\"bearer\":[]}]", """;

        var result = Apply(Operation("/a", Alias, "get", description));

        Assert.Equal(Operation("/a", Three, "get", description), result);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] with no REST provider the fragment passes through as the same string")]
    public void No_provider_changes_nothing()
    {
        var paths = Operation("/a", Alias);

        Assert.Same(paths, SecuritySubstitution.Apply(paths, []));
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC5] the sentinel names a scheme outside the provider-name rule, so "
                        + "no provider can be called it")]
    public void The_sentinel_is_no_provider_name()
    {
        Assert.DoesNotMatch(new Regex(@"^[a-zA-Z0-9._-]+\z"), SecurityMarker.SchemeName);
        Assert.False(ProviderName.IsValid(SecurityMarker.SchemeName));
        Assert.Equal(Marker, SecurityMarker.Sentinel);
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
        var generated = run.Text("ApiLite.OpenApi.g.cs").Replace("\\\"", "\"", StringComparison.Ordinal);

        Assert.Equal(Alias, SecurityMarker.TransitionalBearerAlias);
        Assert.Contains("\"security\":" + SecurityMarker.TransitionalBearerAlias, generated, StringComparison.Ordinal);
    }
}
