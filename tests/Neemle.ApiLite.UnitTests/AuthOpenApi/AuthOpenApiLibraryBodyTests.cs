using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiLibraryBodyTests
{
    private const string Library = """
        namespace Shop
        {
            public class Marked { [McpConfiguredMap] public string? Fields { get; set; } }
            public class Order : Marked { public string Number { get; set; } = ""; }
            public class Bag { [McpConfiguredMap] public string? Tags { get; set; } }
        }
        """;

    private static MetadataReference Image()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ShopLib", AuthOpenApiRuntime.Usings + Library, GeneratorCompileHarness.PlatformReferences(),
            nullable: false, uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(compilation.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static string[] Refusals(string body)
    {
        var source = "namespace H { public class Mine : Shop.Order { } [ApiController(\"\")] public class C { "
            + "[Post(\"x\")] public Task<IResult> A(" + body + " body) => Task.FromResult(Results.Ok()); } }";
        var run = AuthOpenApiRuntime.Generate(source, references: Image());
        return [.. run.Diagnostics.Where(d => d.Id == "APILITE017").Select(d => d.GetMessage())];
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] a marked configured map on a referenced body type, or on a member "
                          + "the host body inherits from a referenced base, is refused with the assembly and the "
                          + "library remedy")]
    [InlineData("Shop.Bag", "'Bag.tags (assembly ShopLib)'")]
    [InlineData("Shop.Order", "'Order.fields (assembly ShopLib)'")]
    [InlineData("Mine", "'Mine.fields (assembly ShopLib)'")]
    public void A_marked_map_of_a_library_is_refused_with_its_assembly(string body, string where)
    {
        var message = Assert.Single(Refusals(body));

        Assert.Contains(where, message);
        Assert.EndsWith("; fix that assembly or remove the reference", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131] a marked configured map of the host's own body keeps the plain refusal")]
    public void A_marked_map_of_the_host_has_no_library_remedy()
    {
        var source = "namespace H { public class Own { [McpConfiguredMap] public string? Fields { get; set; } } "
            + "[ApiController(\"\")] public class C { [Post(\"x\")] public Task<IResult> A(Own body) => "
            + "Task.FromResult(Results.Ok()); } }";

        var message = Assert.Single(AuthOpenApiRuntime.Generate(source).Diagnostics, d => d.Id == "APILITE017")
            .GetMessage();

        Assert.Contains("'Own.fields' carries [McpConfiguredMap]", message);
        Assert.DoesNotContain("fix that assembly", message);
        Assert.DoesNotContain("(assembly", message);
    }
}
