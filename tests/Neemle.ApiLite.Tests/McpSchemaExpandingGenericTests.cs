using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63 (TL round 2, B4): a generic record that holds itself with a growing type argument (Box<T> holds
// Box<List<T>>) has no end to walk: Box<string> reaches Box<List<string>>, which reaches Box<List<List<string>>>, and
// so on. It is refused with an error that names the type, like a record that holds itself, and the walk never runs
// the host out of stack. A generic nested in itself with a SMALLER argument (Wrapper<Wrapper<string>>) ends and keeps
// its schema.
[Trait("Layer", "Unit")]
public sealed class McpSchemaExpandingGenericTests
{
    // The walk runs on a task that has 30 seconds: a regression of this refusal does not end, and a test that does not
    // end would hold the whole run, so it fails instead.
    private static string? Schema(string source, out string error)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaExpandingGeneric",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var envelope = compilation.GetTypeByMetadataName("Probe.Root")!;
        var walk = Task.Run(() =>
        {
            var schema = McpEnvelopeSchema.Build(
                compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, envelope, out var refused);
            return (schema, refused);
        });
        Assert.True(walk.Wait(TimeSpan.FromSeconds(30)), "the schema walk did not end within 30 seconds");
        error = walk.Result.refused;
        return walk.Result.schema;
    }

    [Theory(DisplayName = "a generic record that holds itself with a growing type argument is refused by name")]
    [InlineData("public sealed record Box<T>(Box<List<T>>? Next, T V);")]
    [InlineData("public sealed record Box<T>(Box<T[]>? Next, T V);")]
    [InlineData("public sealed record Box<T>(Box<Dictionary<string, T>>? Next, T V);")]
    [InlineData("public sealed record Box<T>(Pad<T> Pad, T V); public sealed record Pad<T>(Box<List<T>>? Next);")]
    public void An_expanding_generic_is_refused(string declaration)
    {
        var schema = Schema($"[McpEnvelope] public sealed record Root(Box<string> A);\n{declaration}\n", out var error);

        Assert.Null(schema);
        Assert.Contains("Probe.Box", error, StringComparison.Ordinal);
        Assert.Contains("contains itself", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a generic nested in itself with a smaller argument ends and keeps its schema")]
    public void A_generic_nested_with_a_smaller_argument_still_works()
    {
        var schema = Schema(
            "[McpEnvelope] public sealed record Root(Wrapper<Wrapper<string>> W);\n"
            + "public sealed record Wrapper<T>(T Value);\n", out var error);

        Assert.Equal("", error);
        using var document = JsonDocument.Parse("{" + schema + "}");
        var inner = document.RootElement.GetProperty("properties").GetProperty("w").GetProperty("properties")
            .GetProperty("value");
        Assert.Equal("object", inner.GetProperty("type").GetString());
    }

    [Theory(DisplayName = "records nested more than 64 deep are refused by name, and 60 deep is still described")]
    [InlineData(60, true)]
    [InlineData(70, false)]
    public void Nesting_deeper_than_the_cap_is_refused(int depth, bool described)
    {
        var records = string.Concat(Enumerable.Range(1, depth)
            .Select(i => i == depth
                ? $"public sealed record R{i}(string S);\n"
                : $"public sealed record R{i}(R{i + 1} Next);\n"));

        var schema = Schema($"[McpEnvelope] public sealed record Root(R1 First);\n{records}", out var error);

        Assert.Equal(described, schema is not null);
        if (!described) Assert.Contains("nested more than 64 records deep", error, StringComparison.Ordinal);
    }
}
