using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the envelope walk reads its attributes by name, so a source type of the same name
// stands in for one. The shipped attributes always carry a string; a lookalike that carries none, or carries something
// else, is how the arms that read an attribute with no argument, or a non-string one, are reached. None of them is
// reachable with the shipped attributes, and none changes what those write.
[Trait("Layer", "Unit")]
public sealed class McpEnvelopeSchemaForgedTests
{
    private const string Lookalikes = """
        #nullable enable
        using System;
        namespace Neemle.ApiLite
        {
            public sealed class McpEnvelopeAttribute : Attribute { }
            public sealed class McpSchemaProseAttribute : Attribute
            {
                public McpSchemaProseAttribute() { }
                public McpSchemaProseAttribute(object description) { }
            }
            public sealed class McpSchemaFragmentAttribute : Attribute
            {
                public McpSchemaFragmentAttribute() { }
                public McpSchemaFragmentAttribute(object schema) { }
            }
            public sealed class McpSchemaConstAttribute : Attribute
            {
                public McpSchemaConstAttribute() { }
                public McpSchemaConstAttribute(object value) { }
            }
            public sealed class McpFragmentValue<T> { }
            public sealed class ConfiguredFieldMap { }
        }
        namespace Neemle.JsonLite
        {
            public sealed class JsonLiteNameAttribute : Attribute
            {
                public JsonLiteNameAttribute() { }
                public JsonLiteNameAttribute(object name) { }
            }
        }
        namespace Probe
        {
            using Neemle.ApiLite;
            using Neemle.JsonLite;

        """;

    private static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compile(string source, bool lookalikes = true) =>
        GeneratorCompileHarness.Compile(
            "Forged_" + Guid.NewGuid().ToString("N"),
            (lookalikes ? Lookalikes : "#nullable enable\nusing System;\nnamespace Probe\n{\n") + source + "\n}\n",
            GeneratorCompileHarness.PlatformReferences(
                p => Path.GetFileName(p).StartsWith("Neemle.", StringComparison.Ordinal)));

    private static (string? Schema, string Error) Build(string source, bool lookalikes = true, string root = "Root")
    {
        var compilation = Compile(source, lookalikes);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe." + root)!, out var error);
        return (schema, error);
    }

    [Fact(DisplayName = "a prose attribute with no argument, or with one that is no string, states no description, on "
                        + "a property, on a nested type and on the root")]
    public void Prose_without_a_string_describes_nothing()
    {
        var (schema, error) = Build("""
            [McpSchemaProse] public sealed record Inner(string Name);
            [McpEnvelope, McpSchemaProse(5)] public sealed class Root
            {
                [McpSchemaProse] public Inner Plain { get; init; } = null!;
                [McpSchemaProse(7)] public int Number { get; init; }
            }
            """);

        Assert.Equal("", error);
        Assert.DoesNotContain("description", schema);
        Assert.Contains("\"plain\":{\"type\":\"object\"", schema);
        Assert.Contains("\"number\":{\"type\":\"integer\"}", schema);
    }

    [Fact(DisplayName = "a fragment attribute with no argument is no fragment: the property's type is derived")]
    public void A_fragment_without_an_argument_is_not_a_fragment()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root { [McpSchemaFragment] public int Number { get; init; } }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"number\":{\"type\":\"integer\"}", schema);
    }

    [Fact(DisplayName = "a fragment attribute whose argument is no string is the empty fragment, which is refused")]
    public void A_fragment_that_is_no_string_is_refused()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaFragment(5)] public McpFragmentValue<int> V { get; init; } = null!;
            }
            """);

        Assert.Null(schema);
        Assert.Contains("it is not a JSON object", error);
    }

    [Fact(DisplayName = "a const attribute with no argument states no constant")]
    public void A_const_without_an_argument_states_nothing()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root { [McpSchemaConst] public string Kind { get; init; } = ""; }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"kind\":{\"type\":\"string\"}", schema);
    }

    [Fact(DisplayName = "a name attribute with no argument, or one that is no string, leaves the camel-cased name")]
    public void A_name_that_is_no_string_is_not_a_name()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                [JsonLiteName] public int First { get; init; }
                [JsonLiteName(5)] public int Second { get; init; }
            }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"first\":{", schema);
        Assert.Contains("\"second\":{", schema);
    }

    [Fact(DisplayName = "a type named like the configured map, with no dictionary behind it, has no map value")]
    public void A_lookalike_configured_map_has_no_value_type()
    {
        var compilation = Compile("public sealed class Holder { public ConfiguredFieldMap Map = null!; }");
        var field = (IFieldSymbol)compilation.GetTypeByMetadataName("Probe.Holder")!.GetMembers("Map").Single();

        Assert.Null(McpEnvelopeSchema.MapValue(field.Type));
    }

    [Theory(DisplayName = "a class of another assembly is no record this generator can walk, whether or not the "
                          + "compilation declares the attribute that names the runtime")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_foreign_class_is_refused(bool lookalikes)
    {
        var (schema, error) = Build(
            "[McpEnvelope] public sealed class Root { public Uri Address { get; init; } = null!; }"
                .Replace("[McpEnvelope] ", lookalikes ? "[McpEnvelope] " : ""),
            lookalikes);

        Assert.Null(schema);
        Assert.Contains("'address' is System.Uri, which is not a type this generator can express", error);
    }
}
