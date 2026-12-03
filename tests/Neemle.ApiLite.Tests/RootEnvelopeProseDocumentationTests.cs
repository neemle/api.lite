// Provenance: APIL-1 FULL round 1.
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RootEnvelopeProseDocumentationTests
{
    [Fact]
    public void Class_prose_is_published_on_the_root_envelope_schema()
    {
        const string source = """
            using Neemle.ApiLite;

            namespace RootProseProbe;

            [McpEnvelope]
            [McpSchemaProse("Root response description.")]
            public sealed record Reply(string Value);
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "RootProseProbe", source,
            GeneratorCompileHarness.ShippedReferences());

        Assert.DoesNotContain(compilation.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var schema = McpEnvelopeSchema.Build(
            compilation, new(), MapProse.Default,
            compilation.GetTypeByMetadataName("RootProseProbe.Reply")!,
            out var error);

        Assert.NotNull(schema);
        Assert.Equal("", error);

        using var document = JsonDocument.Parse("{" + schema + "}");
        Assert.True(document.RootElement.TryGetProperty(
            "description", out var description),
            "The documented class-level description was omitted.");
        Assert.Equal("Root response description.", description.GetString());
    }
}
