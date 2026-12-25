using System.Text.Json;
using Xunit;
using Golden = Neemle.ApiLite.Tests.ValidationMcpToolsListGoldenTests;

namespace Neemle.ApiLite.Tests;

// APIL-121: the rule keywords of the MCP argument schema, stated exactly where the tool calls the validator.
[Trait("Layer", "Unit")]
public sealed class ValidationMcpSchemaTests
{
    private const string Added = """
        ,
        [property: OneOf("a", "b")] string? Kind,
        [property: Pattern("^x$")] string? Tag,
        [property: Url] string? Link,
        [property: Minimum(1), Maximum(9, Exclusive = true)] int? Rank,
        [property: MaxItems(2)] IReadOnlyList<string>? Items
        """;

    private static readonly string AddedArguments = Golden.Line("""
        "kind":{"type":"string","enum":["a","b"]},
        "tag":{"type":"string","maxLength":1000,"pattern":"^x$"},
        "link":{"type":"string","format":"uri"},
        "rank":{"type":"integer","minimum":1,"exclusiveMaximum":9},
        "items":{"type":"array","maxItems":2}
        """);

    private static BuildProperties Publishing() => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLitePublishValidation"] = "true",
    });

    [Fact(DisplayName = "[UC-026] by default the newer attributes show their keywords and the three gated ones do not")]
    public void The_default_list() =>
        Assert.Equal(
            Golden.Head
            + Golden.Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer","description":"how many"},
                """)
            + AddedArguments + Golden.Tail,
            Golden.Listed(Added, BuildProperties.None));

    [Fact(DisplayName = "[UC-026] ApiLitePublishValidation adds the e-mail format, minLength and maxLength")]
    public void The_published_list() =>
        Assert.Equal(
            Golden.Head
            + Golden.Line("""
                "title":{"type":"string","maxLength":10},"mail":{"type":"string","format":"email"},
                "code":{"type":"string","minLength":2},
                "count":{"type":"integer","description":"how many"},
                """)
            + AddedArguments + Golden.Tail,
            Golden.Listed(Added, Publishing()));

    private const string Shapes = """
        #nullable enable
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Shaped
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Hostile(
                [property: ApiParam("say \"x\""), OneOf("q\"q", "b\\b", "n\nn", "c\u0001c")] string? Set,
                [property: Pattern("\"\\\n\u0001")] string? Text,
                [property: Minimum(2)] Clearable<int> Number);

            public sealed record Loose([property: Maximum(3)] int N)
            {
                [MaxItems(1)] public List<string>? Extra { get; set; }
            }

            public sealed class Things
            {
                [McpTool("hostile.put", Description = "put", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["body.Set = set | choice"])]
                public Task<Outcome<Done>> Put(Hostile body) => null!;

                [McpTool("loose.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Keep(Loose body) => null!;
            }

            [McpToolHost]
            public partial class ShapedHost : McpHost;
        }
        """;

    private static readonly Lazy<JsonElement> Tools = new(() =>
    {
        using var listed = JsonDocument.Parse(Golden.Listed(Shapes, "Shaped.ShapedHost", BuildProperties.None));
        return listed.RootElement.GetProperty("tools").Clone();
    });

    private static JsonElement Argument(string tool, string argument) =>
        Tools.Value.EnumerateArray().Single(t => t.GetProperty("name").GetString() == tool)
            .GetProperty("inputSchema").GetProperty("properties").GetProperty(argument);

    [Theory(DisplayName = "[SEC][UC-026] every spelling of an argument states the declared values and description")]
    [InlineData("set")]
    [InlineData("choice")]
    public void Hostile_values_decode(string spelling)
    {
        var node = Argument("hostile.put", spelling);

        Assert.Equal(
            new[] { "q\"q", "b\\b", "n\nn", "c\u0001c" },
            node.GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal("say \"x\"", node.GetProperty("description").GetString());
    }

    [Fact(DisplayName = "[SEC][UC-026] a hostile pattern decodes, and a Clearable states the bound of its value")]
    public void Pattern_and_wrapped_bound()
    {
        Assert.Equal("\"\\\n\u0001", Argument("hostile.put", "text").GetProperty("pattern").GetString());
        Assert.Equal("""{"type":"integer","minimum":2}""", Argument("hostile.put", "number").GetRawText());
    }

    [Fact(DisplayName = "[UC-026] a shape whose validator the tool does not call states no keyword")]
    public void No_call_no_keywords() =>
        Assert.Equal("""{"type":"integer"}""", Argument("loose.put", "n").GetRawText());
}
