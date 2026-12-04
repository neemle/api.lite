using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-5. The root node of an [McpEnvelope] outputSchema carries the type's own class-level [McpSchemaProse], and
// nothing else about the schema changes. The two goldens below are the exact text the Build of origin/main (c26f996
// on apil-26-port, McpEnvelopeSchema.cs identical to origin/main) returned for a fixed envelope with no class-level
// prose and for one with prose on nested nodes only, captured BEFORE the root prose was added. They stay in the tree
// so a later edit of McpEnvelopeSchema.cs cannot change those bytes unnoticed.
public sealed class RootEnvelopeProseOutputTests
{
    private const string NoClassProse = """
        using System.Collections.Generic;
        using Neemle.ApiLite;

        namespace RootProseGolden;

        public sealed record Line(string Sku, int Quantity);

        [McpEnvelope]
        public sealed record Plain(
            [property: McpSchemaProse("The reply name.")] string Name,
            Line? First,
            List<Line> Lines);
        """;

    private const string NestedProseOnly = """
        using System.Collections.Generic;
        using Neemle.ApiLite;

        namespace RootProseGolden;

        [McpSchemaProse("One line of the reply.")]
        public sealed record Line(string Sku, int Quantity);

        [McpEnvelope]
        public sealed record Nested(
            string Name,
            Line First,
            [property: McpSchemaProse("All the lines.")] List<Line> Lines);
        """;

    private const string NoClassProseGolden = """
        "type":"object","required":["name","first","lines"],"properties":{"name":{"type":"string","description":"The reply name."},"first":{"type":["object","null"],"required":["sku","quantity"],"properties":{"sku":{"type":"string"},"quantity":{"type":"integer"}}},"lines":{"type":"array","items":{"type":"object","required":["sku","quantity"],"properties":{"sku":{"type":"string"},"quantity":{"type":"integer"}}}}}
        """;

    private const string NestedProseOnlyGolden = """
        "type":"object","required":["name","first","lines"],"properties":{"name":{"type":"string"},"first":{"description":"One line of the reply.","type":"object","required":["sku","quantity"],"properties":{"sku":{"type":"string"},"quantity":{"type":"integer"}}},"lines":{"type":"array","description":"All the lines.","items":{"description":"One line of the reply.","type":"object","required":["sku","quantity"],"properties":{"sku":{"type":"string"},"quantity":{"type":"integer"}}}}}
        """;

    [Fact(DisplayName = "an envelope with no class-level prose keeps its schema byte for byte")]
    public void An_envelope_without_class_prose_is_unchanged()
    {
        Assert.Equal(NoClassProseGolden, Schema(NoClassProse, "Plain"));
    }

    [Fact(DisplayName = "an envelope with prose on nested nodes only keeps its schema byte for byte")]
    public void An_envelope_with_nested_prose_only_is_unchanged()
    {
        Assert.Equal(NestedProseOnlyGolden, Schema(NestedProseOnly, "Nested"));
    }

    [Fact(DisplayName = "class prose on the root envelope is the only change: one description in front of the unchanged node")]
    public void Root_prose_is_added_in_front_and_changes_nothing_else()
    {
        var withProse = NoClassProse.Replace("[McpEnvelope]", "[McpEnvelope]\n[McpSchemaProse(\"Root \\\"quoted\\\" description.\")]");
        Assert.NotEqual(NoClassProse, withProse);

        var schema = Schema(withProse, "Plain");

        Assert.Equal("\"description\":\"Root \\\"quoted\\\" description.\"," + Schema(NoClassProse, "Plain"), schema);
        using var document = JsonDocument.Parse("{" + schema + "}");
        Assert.Equal("Root \"quoted\" description.", document.RootElement.GetProperty("description").GetString());
        Assert.Equal("object", document.RootElement.GetProperty("type").GetString());
    }

    private static string Schema(string source, string envelope)
    {
        var compilation = GeneratorCompileHarness.Compile("RootProseGolden", source, GeneratorCompileHarness.ShippedReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ":" + d.GetMessage()));

        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("RootProseGolden." + envelope)!, out var error);

        Assert.Equal("", error);
        Assert.NotNull(schema);
        return schema!;
    }
}
