using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using Neemle.ApiLite.Tests.AuthFixtures;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

// APIL-147: the OpenAPI alternatives of an action that restricts its caller, and the two build diagnostics of its list.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class SchemeDocumentTests
{
    private static readonly IAuthenticationProvider[] Providers = [Bearer("a"), Bearer("b"), Bearer("c")];

    private static string Listing(string list) => "[{\"@apilite.rest:" + list + "\":[]}]";

    [Theory(DisplayName = "[UC-030] [APIL-147 AC1] a listed action is rewritten to the listed REST providers as "
        + "separate alternatives, in provider order")]
    [InlineData("a", """[{"a":[]}]""")]
    [InlineData("c,a", """[{"a":[]},{"c":[]}]""")]
    [InlineData("b,zz", """[{"b":[]}]""")]
    public void The_listed_providers_are_written(string list, string security)
    {
        var written = SecuritySubstitution.Apply(Operation("/a", Listing(list)), Providers);

        Assert.Equal(Operation("/a", security), written);
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-147 AC3] a list with no REST provider keeps its marker, never [], and "
        + "the start-up check refuses it")]
    public void A_list_without_a_provider_is_left_and_refused()
    {
        var paths = Operation("/a", Listing("zz"));

        var written = SecuritySubstitution.Apply(paths, Providers);

        Assert.Same(paths, written);
        var refused = Assert.Throws<InvalidOperationException>(
            () => SecurityDeclarationCheck.Require(written, Providers));
        Assert.Contains("@apilite.rest:zz", refused.Message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-147 AC1] each operation is written from its own list")]
    public void Each_operation_has_its_own_alternatives()
    {
        var paths = string.Join(
            ",", Operation("/a", Listing("b")), Operation("/b", Marker), Operation("/c", Listing("c")));

        var written = SecuritySubstitution.Apply(paths, Providers);

        Assert.Equal(
            string.Join(
                ",",
                Operation("/a", """[{"b":[]}]"""),
                Operation("/b", """[{"a":[]},{"b":[]},{"c":[]}]"""),
                Operation("/c", """[{"c":[]}]""")),
            written);
    }

    [Theory(DisplayName = "[SEC][UC-030] [APIL-147] a value that only begins or only ends like the listed marker "
        + "passes through")]
    [InlineData("""[{"@apilite.rest:a":["x"]}]""")]
    [InlineData("""[{"other:a":[]}]""")]
    public void A_near_marker_is_left(string security)
    {
        var paths = Operation("/a", security);

        Assert.Same(paths, SecuritySubstitution.Apply(paths, Providers));
    }

    private static string Composed(string security, params string[] schemes) => OpenApiDocument.Compose(
        new OpenApiInfo("t", "v"), Operation("/a", security), "",
        [.. schemes.Select(name => new OpenApiSecurityScheme(name, "http", "bearer"))]);

    [Fact(DisplayName = "[UC-030] [APIL-147 AC3] Compose writes one requirement per name the action declared, in the "
        + "declared order")]
    public void Compose_writes_the_declared_names()
    {
        var document = Composed(Listing("c,a"), "a", "b", "c");

        Assert.Contains("\"security\":[{\"c\":[]},{\"a\":[]}]", document);
    }

    [Fact(DisplayName = "[SEC][UC-030] [APIL-147 AC3] Compose refuses a declared name it was given no scheme for")]
    public void Compose_refuses_an_undeclared_name()
    {
        var refused = Assert.Throws<ArgumentException>(() => Composed(Listing("a,zz"), "a"));

        Assert.Contains("'zz'", refused.Message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-147 AC2] the generator and the runtime read one spelling of the listed marker")]
    public void The_marker_has_one_spelling()
    {
        Assert.Equal(Neemle.ApiLite.SecurityMarker.ListPrefix, Neemle.ApiLite.Generator.SecurityMarker.ListPrefix);
        Assert.Equal(Neemle.ApiLite.SecurityMarker.ListSuffix, Neemle.ApiLite.Generator.SecurityMarker.ListSuffix);
        Assert.Equal(
            Neemle.ApiLite.SecurityMarker.ListPrefix + "a,b" + Neemle.ApiLite.SecurityMarker.ListSuffix,
            Listing("a,b"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-147 AC1] [AC6] the served document lists a restricted action's providers, "
        + "an unrestricted one every provider, and is valid OpenAPI")]
    public async Task The_served_document()
    {
        await using var app = await SchemeFixture.StartAsync(o =>
        {
            o.Auth.Rest.Use(new HeaderProvider("jwt")).Use(new HeaderProvider("key"));
            o.Auth.Mcp.Use(new HeaderProvider("jwt")).Use(new HeaderProvider("key"));
        });
        using var client = app.Client(100);

        var served = await client.GetStringAsync(new ApiLiteOptions().OpenApiPath);

        using var document = JsonDocument.Parse(served);
        string Security(string path) => document.RootElement.GetProperty("paths").GetProperty(path)
            .GetProperty("get").GetProperty("security").GetRawText();
        Assert.Equal("""[{"key":[]}]""", Security("/api/v1/sch/key"));
        Assert.Equal("""[{"jwt":[]},{"key":[]}]""", Security("/api/v1/sch/pair"));
        Assert.Equal("""[{"jwt":[]},{"key":[]}]""", Security("/api/v1/sch/any"));
        Assert.Empty(OpenApiValidator.Validate(served).Findings);
    }

    private const string Lists = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace L;

        [ApiController("l")]
        public class ListsController
        {
            [Authorize(Scheme = "a, b")] [Get("spaced")] public Task<IResult> Spaced() => null!;

            [Authorize(Scheme = "a,,b")] [Get("hole")] public Task<IResult> Hole() => null!;

            [Authorize(Scheme = "a,b,a")] [Get("twice")] public Task<IResult> Twice() => null!;

            [Authorize(Scheme = "a")] [Get("one")] public Task<IResult> One() => null!;

            [Authorize(Scheme = "a,b")] [Get("two")] public Task<IResult> Two() => null!;

            [Authorize(Scheme = "a.b,c_d,e-f")] [Get("marks")] public Task<IResult> Marks() => null!;

            [Authorize] [Get("any")] public Task<IResult> Any() => null!;
        }
        """;

    private static GeneratorCompileHarness.Outcome Generate(IIncrementalGenerator generator)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Lists", Lists, references), generator);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-147 AC4] a malformed element is APILITE067 and a repeated name "
        + "APILITE051, with their texts, and a well-formed list is neither")]
    public void The_lists_are_diagnosed_at_build_time()
    {
        var found = Generate(new ApiGenerator()).Diagnostics
            .Where(d => d.Id is "APILITE067" or "APILITE051")
            .Select(d => d.Id + " " + d.Severity + " " + d.GetMessage())
            .Order(StringComparer.Ordinal).ToArray();

        const string rule = " The list is split on ',' with nothing trimmed, and each element is letters, digits, "
            + "'.', '_' and '-'.";
        Assert.Equal(
            [
                "APILITE051 Error Action 'Twice' (route '/api/v1/l/twice') names 'a' twice in "
                    + "[Authorize(Scheme = \"a,b,a\")]. Name each provider once.",
                "APILITE067 Error Action 'Hole' (route '/api/v1/l/hole') declares [Authorize(Scheme = \"a,,b\")] with "
                    + "the element '', which is not a provider name." + rule,
                "APILITE067 Error Action 'Spaced' (route '/api/v1/l/spaced') declares [Authorize(Scheme = \"a, b\")] "
                    + "with the element ' b', which is not a provider name." + rule,
            ],
            found);
    }
}
