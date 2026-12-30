using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ConfiguredMapContainerTests
{
    private const string Container = "fields";

    [Fact(DisplayName = "the MCP outputSchema DECLARES the marked container and does not expand it")]
    public void The_mcp_schema_declares_the_container_without_enumerating_it()
    {
        var node = McpNode(Envelope("""[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; }"""));

        Assert.Equal("\"object\"", node.GetProperty("type").GetRawText());
        Assert.False(node.TryGetProperty("properties", out _),
            "an expanded container would name keys the derivation cannot know: a scope's configured fields "
            + "are rows, and this schema is a build-time walk over a C# record");
        Assert.Equal(JsonValueKind.Object, node.GetProperty("additionalProperties").ValueKind);
    }

    [Fact(DisplayName = "the MCP container's prose is the library default when the host supplies none")]
    public void The_mcp_prose_is_the_default_without_a_host_sentence()
    {
        var node = McpNode(Envelope("""[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; }"""));

        Assert.StartsWith(MapProse.Default + " ", node.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the container's values are declared as scalars — string, number, boolean, or null for unset")]
    public void The_container_values_are_declared_scalars()
    {
        var node = McpNode(Envelope("""[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; }"""));

        Assert.Equal(
            """["string","number","boolean","null"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "a nullable marked container is the null union of object, so absent and empty stay different")]
    public void A_nullable_container_is_a_null_union()
    {
        var node = McpNode(Envelope("""[McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; init; }"""));

        Assert.Equal("""["object","null"]""", node.GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "the marker on a property that is not a string-keyed map is refused, naming what it is")]
    public void The_marker_needs_a_container_to_mark()
    {
        var error = McpError(Envelope("""[McpConfiguredMap] public string Fields { get; init; }"""));

        Assert.Contains("is not a", error, StringComparison.Ordinal);
        Assert.Contains("string-keyed map", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marker over a map of records is refused, because it would publish scalars over objects")]
    public void The_marker_refuses_a_map_whose_values_are_not_scalars()
    {
        var error = McpError(Envelope(
            """[McpConfiguredMap] public IReadOnlyDictionary<string, Nested> Fields { get; init; }""",
            "public sealed record Nested(string Only);"));

        Assert.Contains("scalar", error, StringComparison.Ordinal);
        Assert.Contains("Nested", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marker beside [McpSchemaFragment] is refused — two statements about one schema node")]
    public void The_marker_and_a_hand_written_fragment_cannot_share_a_node()
    {
        var error = McpError(Envelope(
            """
            [McpConfiguredMap]
            [McpSchemaFragment("{\"type\":\"object\"}")]
            public IReadOnlyDictionary<string, object?> Fields { get; init; }
            """));

        Assert.Contains("McpSchemaFragment", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marker beside [McpSchemaProse] is refused — the marker publishes the description itself")]
    public void The_marker_and_property_prose_cannot_share_a_node()
    {
        var error = McpError(Envelope(
            """
            [McpConfiguredMap]
            [McpSchemaProse("a second sentence")]
            public IReadOnlyDictionary<string, object?> Fields { get; init; }
            """));

        Assert.Contains("McpSchemaProse", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the OpenAPI fragment declares the same container unexpanded, and its prose is the OpenAPI one")]
    public void The_openapi_fragment_declares_the_container_unexpanded()
    {
        var node = OpenApiNode(Body("""[Neemle.ApiLite.McpConfiguredMap] public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }"""));

        Assert.Equal("\"object\"", node.GetProperty("type").GetRawText());
        Assert.False(node.TryGetProperty("properties", out _));
        Assert.Equal(
            """["string","number","boolean","null"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
        Assert.StartsWith(MapProse.Default + " ", node.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an application states the container sentence of each surface in assembly metadata, and characters an editorconfig value would cut survive")]
    public void The_application_states_the_sentences_in_assembly_metadata()
    {
        const string Sentence = "Keys come from the C# registry; see #fields.";
        var fixture = Body("""[Neemle.ApiLite.McpConfiguredMap] public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }""")
            .Replace("namespace ShapedProbe;",
                "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.OpenApiMapProse\", \"" + Sentence + "\")]\n"
                + "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.McpMapProse\", \"MCP: " + Sentence + "\")]\n"
                + "namespace ShapedProbe;", StringComparison.Ordinal);

        Assert.StartsWith(Sentence + " ", OpenApiNode(fixture).GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Equal("MCP: " + Sentence, MapProse.Read(Compile(fixture), MapProse.McpKey));
    }

    [Fact(DisplayName = "the OpenAPI fragment is emitted in two parts: the static schemas, and an injection point naming the container and its pointer")]
    public void The_openapi_fragment_declares_where_the_expansion_goes()
    {
        var generated = OpenApi(Body("""[Neemle.ApiLite.McpConfiguredMap] public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }"""));
        var injection = JsonDocument.Parse("[" + Constant(generated, "ConfiguredMaps") + "]").RootElement;

        var only = Assert.Single(injection.EnumerateArray().ToList());
        Assert.Equal("Payload", only.GetProperty("schema").GetString());
        Assert.Equal(Container, only.GetProperty("container").GetString());
        Assert.Equal("/components/schemas/Payload/properties/fields", only.GetProperty("pointer").GetString());
    }

    [Fact(DisplayName = "a DTO with no marker emits its plain schema node, and no injection point at all")]
    public void An_unmarked_dto_is_unchanged()
    {
        var generated = OpenApi(Body("public string? Name { get; set; }"));

        Assert.Equal(
            """
            "Payload":{"type":"object","properties":{"name":{"type":"string"}}}
            """,
            Constant(generated, "Schemas"));
        Assert.Equal("", Constant(generated, "ConfiguredMaps"));
    }

    [Fact(DisplayName = "the OpenAPI walk refuses the same marker the MCP walk refuses, as APILITE017 rather than a silent fragment")]
    public void The_openapi_walk_refuses_an_undeclarable_container()
    {
        var diagnostics = OpenApiDiagnostics(Body("[Neemle.ApiLite.McpConfiguredMap] public string? Fields { get; set; }"));

        var only = Assert.Single(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList());
        Assert.Equal("APILITE017", only.Id);
        Assert.Contains("string-keyed map", only.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the attribute collision is refused by the two walks this test drives, the OpenAPI fragment and the MCP outputSchema, so one declaration is never legal for one surface and illegal for the other")]
    public void Both_walks_refuse_the_same_collision()
    {
        const string colliding = """
            [Neemle.ApiLite.McpConfiguredMap]
            [Neemle.ApiLite.McpSchemaProse("a second sentence")]
            public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }
            """;

        var openApi = OpenApiDiagnostics(Body(colliding));
        var mcp = McpError(Envelope(
            """
            [McpConfiguredMap]
            [McpSchemaProse("a second sentence")]
            public IReadOnlyDictionary<string, object?> Fields { get; init; }
            """));

        var only = Assert.Single(openApi.Where(d => d.Severity == DiagnosticSeverity.Error).ToList());
        Assert.Equal("APILITE017", only.Id);
        Assert.Contains("McpSchemaProse", only.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("McpSchemaProse", mcp, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a collision the OpenAPI walk refuses emits NO injection point, so a refusal is never published as a declared container")]
    public void A_refused_collision_publishes_no_injection_point()
    {
        var (generated, _) = RunOpenApi(Body("""
            [Neemle.ApiLite.McpConfiguredMap]
            [Neemle.ApiLite.McpSchemaProse("a second sentence")]
            public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }
            """));

        Assert.Equal("", Constant(generated, "ConfiguredMaps"));
    }

    [Fact(DisplayName = "a marked container BELOW the top level of a body shape is refused, because a request is "
                        + "checked for configured-map values on the body type's own members only")]
    public void A_buried_container_is_refused()
    {
        var diagnostics = OpenApiDiagnostics(Body(
            "public Inner? Inner { get; set; }",
            """
            public sealed class Inner
            {
                [Neemle.ApiLite.McpConfiguredMap]
                public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }
            }
            """));

        var only = Assert.Single(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList());
        Assert.Equal("APILITE017", only.Id);
        Assert.Contains("below the top level", only.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Payload.inner.fields", only.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the MCP walk DOES reach that same buried container and declares it, and the OpenAPI document "
                        + "would declare it too, which is why the body walk refuses it")]
    public void The_mcp_walk_reaches_what_the_openapi_walk_refuses()
    {
        var node = JsonDocument.Parse("{" + Built(Envelope(
            "public Inner Inner { get; init; } = new();",
            """
            public sealed class Inner
            {
                [McpConfiguredMap]
                public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;
            }
            """), out _) + "}").RootElement
            .GetProperty("properties").GetProperty("inner").GetProperty("properties").GetProperty(Container);

        Assert.Equal("\"object\"", node.GetProperty("type").GetRawText());
        Assert.False(node.TryGetProperty("properties", out _));
    }

    [Fact(DisplayName = "a body shape whose nested types carry no marker is not disturbed by the reachability check")]
    public void An_unmarked_nested_type_is_left_alone()
    {
        var generated = OpenApi(Body(
            "public Inner? Inner { get; set; }",
            "public sealed class Inner { public string? Only { get; set; } }"));

        Assert.Equal(
            "\"Payload\":{\"type\":\"object\",\"properties\":{\"inner\":{\"$ref\":\"#/components/schemas/Inner\"}}},"
            + "\"Inner\":{\"type\":\"object\",\"properties\":{\"only\":{\"type\":\"string\"}}}",
            Constant(generated, "Schemas"));
    }

    [Fact(DisplayName = "the marker is ONE attribute the product ships, declared for a property and never for a type and never twice - this test reflects over that attribute and drives no walk")]
    public void The_marker_is_one_attribute_and_it_targets_a_property()
    {
        var usage = typeof(McpConfiguredMapAttribute)
            .GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>()
            .Single();

        Assert.Equal(AttributeTargets.Property, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }

    [Fact(DisplayName = "the marker's metadata name is PRIVATE to the one point, so no surface can read the literal and ask the attribute question for itself - the relocation that nothing saw was written by reading it, and widening it back to internal is what this test refuses")]
    public void The_marker_literal_is_unreadable_outside_the_one_point()
    {
        var literal = typeof(ConfiguredMapContainer).GetField(
            "MarkerAttribute",
            System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);

        Assert.NotNull(literal);
        Assert.True(
            literal!.IsPrivate,
            "MarkerAttribute must stay private to ConfiguredMapContainer. A surface that can read the marker's "
            + "metadata name can reproduce the whole decision locally while still reaching this reader the "
            + "pinned number of times, which is the relocation the source fence's call count cannot see.");
        Assert.Equal(typeof(McpConfiguredMapAttribute).FullName, literal.GetRawConstantValue());
    }

    [Fact(DisplayName = "the decision is a token no surface can mint: ConfiguredMapContainer.Verdict declares exactly one constructor and it is private, so a walk that answered for itself has nothing to hand the questions or the publishing door")]
    public void The_verdict_cannot_be_minted_outside_the_one_point()
    {
        var ctors = typeof(ConfiguredMapContainer.Verdict).GetConstructors(
            System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);

        var only = Assert.Single(ctors);
        Assert.True(
            only.IsPrivate,
            "Verdict's only constructor must stay private to Verdict itself. A constructor a surface can call "
            + "is a scope-shaped answer a surface can fabricate, and the trace goes back to being a call "
            + "count that proves the calls happened and not that the answer came from here.");
    }

    [Fact(DisplayName = "the container's schema node cannot be published without a verdict: Node takes the token the one point mints, which is what makes a locally-decided answer unpublishable rather than merely discouraged")]
    public void The_publishing_door_takes_the_verdict()
    {
        var node = typeof(ConfiguredMapContainer).GetMethod(
            "Node",
            System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);

        Assert.NotNull(node);
        Assert.Equal(typeof(ConfiguredMapContainer.Verdict), node!.GetParameters()[0].ParameterType);

        foreach (var asking in new[] { "Alone", "Declarable" })
        {
            var question = typeof(ConfiguredMapContainer).GetMethod(
                asking,
                System.Reflection.BindingFlags.Static
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Public);

            Assert.NotNull(question);
            Assert.Equal(typeof(ConfiguredMapContainer.Verdict), question!.GetParameters()[0].ParameterType);
        }
    }

    private static JsonElement McpNode(string fixture) =>
        JsonDocument.Parse("{" + Built(fixture, out _) + "}").RootElement
            .GetProperty("properties").GetProperty(Container);

    private static string McpError(string fixture)
    {
        var schema = Built(fixture, out var error);
        Assert.Null(schema);
        Assert.NotEqual("", error);
        return error;
    }

    private static string? Built(string fixture, out string error)
    {
        var compilation = Compile(fixture);
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ":" + d.GetMessage()));

        var envelope = compilation.GetTypeByMetadataName("ShapedProbe.ProbeEnvelope");
        Assert.NotNull(envelope);
        return McpEnvelopeSchema.Build(compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, envelope!, out error);
    }

    private static JsonElement OpenApiNode(string fixture) =>
        JsonDocument.Parse("{" + Constant(OpenApi(fixture), "Schemas") + "}").RootElement
            .GetProperty("Payload").GetProperty("properties").GetProperty(Container);

    private static string OpenApi(string fixture)
    {
        var (generated, diagnostics) = RunOpenApi(fixture);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
        Assert.False(string.IsNullOrWhiteSpace(generated), "the generator produced no ApiLite.OpenApi.g.cs");
        return generated;
    }

    private static Diagnostic[] OpenApiDiagnostics(string fixture) => RunOpenApi(fixture).Diagnostics;

    private static (string Generated, Diagnostic[] Diagnostics) RunOpenApi(string fixture)
    {
        CSharpGeneratorDriver.Create(new OpenApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(fixture), out var output, out var diagnostics);

        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.OpenApi.g.cs", StringComparison.Ordinal))
            .Select(t => t.ToString()));

        return (text, [.. diagnostics]);
    }

    private static string Constant(string generated, string name)
    {
        var marker = $"public const string {name} = \"";
        var start = generated.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the generated file declares no {name} constant: {generated}");
        start += marker.Length;
        var end = generated.IndexOf("\";", start, StringComparison.Ordinal);
        Assert.True(end > start || generated[start] == '"', $"the {name} constant is never closed: {generated}");
        return generated.Substring(start, end - start).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    private static string Envelope(string property, string extra = "") => $$"""
        using System.Collections.Generic;
        using Neemle.ApiLite;

        namespace ShapedProbe;

        {{extra}}

        [McpEnvelope]
        public sealed class ProbeEnvelope
        {
            public string Key { get; init; } = "";

            {{property}}
        }
        """;

    private static string Body(string property, string extra = "") => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ShapedProbe;

        [ApiController]
        public class ProbeController
        {
            [Post("things")]
            public System.Threading.Tasks.Task<IResult> Create(Payload body) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }

        public sealed class Payload
        {
            {{property}}
        }

        {{extra}}
        """;

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compiles(
        CSharpCompilation.Create(
            "ShapedProbe_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            References,
            new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

    private static readonly MetadataReference[] References = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
        .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
        .ToArray();
}
