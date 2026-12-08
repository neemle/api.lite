using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): a fragment on a property whose type is a record the walk CAN derive. The refusal
// is reached by probing the property (the probe walks the record without counting a place or defining it), so a
// record nested in the probed property is walked in probing mode and still refused with the reason of the fragment.
[Trait("Layer", "Unit")]
public sealed class McpEnvelopeSchemaProbeTests
{
    private const string Prefix =
        "#nullable enable\nusing System; using System.Collections.Generic; using Neemle.ApiLite;\nnamespace Probe;\n";

    private static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compile(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeProbe_" + Guid.NewGuid().ToString("N"), Prefix + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    private static (string? Schema, string Error) Build(string source)
    {
        var compilation = Compile(source);
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe.Root")!, out var error);
        return (schema, error);
    }

    [Theory(DisplayName = "a fragment over a record the walk can derive is refused, whatever the record nests")]
    [InlineData("public sealed record Inner(string Name);")]
    [InlineData("public sealed record Inner(string Name, Deep Below); public sealed record Deep(int Depth);")]
    public void A_fragment_over_a_derivable_record_is_refused(string records)
    {
        var (schema, error) = Build($$"""
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaFragment("{\"type\":\"object\"}")] public Inner Value { get; init; } = null!;
            }
            {{records}}
            """);

        Assert.Null(schema);
        Assert.Contains("'value' carries [McpSchemaFragment], but this generator CAN derive", error);
    }
    [Fact(DisplayName = "a record that doubles and cannot be walked is refused where its definition is written, "
                        + "with the walk's own reason, and no definition is kept")]
    public void A_definition_that_cannot_be_written_is_refused()
    {
        var compilation = Compile("""
            public sealed record Deep(string Name);
            public sealed record Inner(Deep Below);
            [McpEnvelope] public sealed record Root(Inner First, Inner Second);
            """);
        Func<string, INamedTypeSymbol> type = name => compilation.GetTypeByMetadataName("Probe." + name)!;
        // The state the first walk leaves for a record two places reach that holds a record two places reach, with
        // the record already on the stack the second walk is in: the one case the definition cannot be written.
        var walk = new McpSchemaWalk(new McpSchemaSettings("", WireMembers.DefaultIgnoreNames));
        walk.Stack.Add(type("Root"));
        walk.Count(type("Inner"));
        walk.Count(type("Inner"));
        walk.Stack.Add(type("Inner"));
        walk.Count(type("Deep"));
        walk.Count(type("Deep"));
        walk.StartEmitting();
        Assert.True(walk.NeedsDefinition(type("Inner")));

        var written = McpEnvelopeSchema.Body(
            new McpSchemaContext(compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, walk),
            type("Inner"), "\"object\"", out _, out var error);

        Assert.False(written);
        Assert.Contains("contains itself", error, StringComparison.Ordinal);
        Assert.False(walk.HasDefinition(type("Inner")));
    }
    [Fact(DisplayName = "asking whether a fragment's property could be derived leaves no trace in the walk: a record "
                        + "the probe passed through is still written in place")]
    public void A_probe_leaves_no_trace_in_the_walk()
    {
        // Frag cannot be derived (its Bad member has no schema), so its fragment stands. Its probe passes through X,
        // which the real walk reaches once: had the probe counted X, X would double and be written as a definition.
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaFragment("{\"type\":\"object\"}")] public Wrapper Frag { get; init; } = null!;
                public X Real { get; init; } = null!;
            }
            public sealed record Wrapper(X Inside, System.Text.Json.JsonElement Bad);
            public sealed record X(Y First, Y Second);
            public sealed record Y(string Name);
            """);

        Assert.True(schema is not null, error);
        Assert.DoesNotContain("$ref", schema, StringComparison.Ordinal);
        Assert.DoesNotContain("$defs", schema, StringComparison.Ordinal);
        Assert.Contains("\"first\"", schema, StringComparison.Ordinal);
    }
}
