using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115: where a whole-number bound is compared in decimal, the refusal and the published schema name the integer
// compared. A bound compared as a double, and one whose shortest text writes that integer, keep the shortest text.
[Trait("Layer", "Unit")]
public sealed class BoundTextTests
{
    private const string Members = """
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class Body
        {
            [Maximum(288230376151711744.0)] public long Whole { get; set; }
            [Minimum(-288230376151711744.0, Exclusive = true)] public decimal? Low { get; set; }
            [Maximum(1E+20)] public decimal Round { get; set; }
            [Maximum(288230376151711744.0)] public double Real { get; set; }
        }
        """;

    private const string Endpoints = """
        #nullable enable
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace Probe
        {
            [ApiController("bounds")]
            public sealed class BoundController
            {
                [Get("q")]
                public Task<IResult> Q(
                    [ApiParam("m", Maximum = 288230376151711744)] long? most,
                    [ApiParam("l", Minimum = -288230376151711744)] decimal? least,
                    [ApiParam("r", Maximum = 288230376151711744)] double? real,
                    [ApiParam("e", Maximum = 1E+19)] long? exact) => null!;
            }
        }
        """;

    [Theory(DisplayName = "[UC-026] a body schema names the number a whole-number bound is compared as")]
    [InlineData("Whole", ",\"maximum\":288230376151711744")]
    [InlineData("Low", ",\"exclusiveMinimum\":-288230376151711744")]
    [InlineData("Round", ",\"maximum\":1E+20")]
    [InlineData("Real", ",\"maximum\":2.8823037615171174E+17")]
    public void A_body_schema(string member, string expected)
    {
        var body = GeneratorCompileHarness.Compile("BoundBody", Members, GeneratorCompileHarness.PlatformReferences())
            .GetTypeByMetadataName("Probe.Body")!;
        var rules = ValidationRules.Read(body.GetMembers(member).OfType<IPropertySymbol>().Single(), true);

        Assert.Equal(expected, ValidationSchemaKeywords.Render(rules, true, "3.1.0"));
    }

    [Theory(DisplayName = "[UC-026] the OpenAPI document states the number a query bound is compared as")]
    [InlineData("{\"type\":\"integer\",\"maximum\":288230376151711744}")]
    [InlineData("{\"type\":\"number\",\"minimum\":-288230376151711744}")]
    [InlineData("{\"type\":\"number\",\"maximum\":2.8823037615171174E+17}")]
    [InlineData("{\"type\":\"integer\",\"maximum\":1E+19}")]
    public void A_query_schema(string schema) =>
        Assert.Contains(schema, Literals(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs"), StringComparison.Ordinal);

    [Theory(DisplayName = "[UC-026] the refusal of a query bound compared as a double, or written as the integer "
                          + "compared already, keeps the shortest text")]
    [InlineData("real must be at most 2.8823037615171174E+17")]
    [InlineData("exact must be at most 1E+19")]
    [InlineData("most must be at most 288230376151711744")]
    [InlineData("least must be at least -288230376151711744")]
    public void A_query_refusal(string message) =>
        Assert.Contains(message, Literals(new ApiGenerator(), "ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);

    // The values of the string literals of one generated file, so no escaping of the emitted C# is compared.
    private static string Literals(IIncrementalGenerator generator, string file)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("BoundDoc", Endpoints, GeneratorCompileHarness.PlatformReferences()),
            generator);

        return string.Join("\n", run.Output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(file, StringComparison.Ordinal))
            .SelectMany(t => t.GetRoot().DescendantTokens())
            .Where(t => t.IsKind(SyntaxKind.StringLiteralToken))
            .Select(t => t.ValueText));
    }
}
