// Section 803 provenance: APIL-102, FULL, round 4.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class InheritedOverrideAttackTests
{
    [Fact]
    public void Refused_pattern_on_referenced_base_is_reported_through_host_override()
    {
        const string librarySource = """
            using Neemle.ApiLite.Validation;

            namespace Contracts;

            public class BaseRequest
            {
                [Pattern("(?=a)")]
                protected virtual string? Code { get; set; }
            }
            """;

        var references = GeneratorCompileHarness.ShippedReferences();
        var library = GeneratorCompileHarness.Compile(
            "OverrideContracts", librarySource, references);

        using var image = new MemoryStream();
        var emit = library.Emit(image);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));

        const string hostSource = """
            using Contracts;

            namespace Host;

            public sealed class Request : BaseRequest
            {
                protected override string? Code { get; set; }
            }
            """;

        var host = GeneratorCompileHarness.Compile(
            "OverrideHost",
            [GeneratorCompileHarness.Parse(hostSource, path: "/proj/Request.cs")],
            [.. references, MetadataReference.CreateFromImage(image.ToArray())]);

        Assert.DoesNotContain(host.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var result = GeneratorCompileHarness.Run(host, new ValidationGenerator());

        Assert.Contains(result.Diagnostics, d => d.Id == "APILITE032");
    }
}
