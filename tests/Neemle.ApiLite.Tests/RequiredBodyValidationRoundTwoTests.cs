// Provenance: APIL-1 FULL round 2.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RequiredBodyValidationRoundTwoTests
{
    [Theory]
    [InlineData("Guid", false)]
    [InlineData("Guid?", false)]
    [InlineData("Guid", true)]
    [InlineData("Guid?", true)]
    public void Referenced_required_body_does_not_break_consumer_compilation(
        string propertyType, bool generateDependencyValidator)
    {
        var references = References();
        var contracts = GeneratorCompileHarness.Compile(
            "RequiredContracts",
            $$"""
            using System;
            using Neemle.ApiLite.Validation;

            namespace Contracts;

            public sealed record Payload(
                [property: Required] {{propertyType}} Id);
            """,
            references);

        AssertClean(contracts.GetDiagnostics());
        Compilation dependency = contracts;

        if (generateDependencyValidator)
        {
            var generated = GeneratorCompileHarness.Run(
                contracts, new ValidationGenerator());
            AssertClean(generated.Diagnostics);
            dependency = generated.Output;
        }

        using var image = new MemoryStream();
        var emitted = dependency.Emit(image);
        Assert.True(emitted.Success,
            string.Join(Environment.NewLine, emitted.Diagnostics));

        var reference = MetadataReference.CreateFromImage(image.ToArray());
        var run = Generate(
            "", "Contracts.Payload", "Payload",
            references.Append(reference));

        AssertClean(run.Diagnostics);
        AssertClean(run.Output.GetDiagnostics());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Required_type_parameter_closed_over_guid_compiles(
        bool nested)
    {
        var declaration = nested
            ? """
              public static class Outer<T>
              {
                  public sealed record Payload([property: Required] T Id);
              }
              """
            : """
              public sealed record Payload<T>([property: Required] T Id);
              """;

        var bodyType = nested
            ? "Probe.Outer<System.Guid>.Payload"
            : "Probe.Payload<System.Guid>";

        var run = Generate(
            declaration, bodyType, "Payload", References());

        AssertClean(run.Diagnostics);
        AssertClean(run.Output.GetDiagnostics());
    }

    [Fact]
    public void Nullable_struct_body_keeps_its_underlying_required_validation()
    {
        var run = Generate(
            """
            public readonly record struct Payload(
                [property: Required] Guid Id);
            """,
            "Probe.Payload?", "Nullable", References());

        AssertClean(run.Diagnostics);
        AssertClean(run.Output.GetDiagnostics());

        Assert.Contains(
            "Id is required",
            run.Text("ApiLite.Validators.g.cs"),
            StringComparison.Ordinal);

        Assert.Contains(
            "GeneratedValidation.Validate(",
            run.Text("ApiLite.Endpoints.g.cs"),
            StringComparison.Ordinal);
    }

    private static MetadataReference[] References() =>
        GeneratorCompileHarness.PlatformReferencesWith(
            new[]
            {
                typeof(ApiControllerAttribute).Assembly.Location,
                typeof(RequiredBodyValidationRoundTwoTests).Assembly.Location
            });

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations,
        string bodyType,
        string jsonMember,
        IEnumerable<MetadataReference> references)
    {
        var source = $$"""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            // Ensures a local GeneratedValidation exists, isolating
            // missing-overload failures from missing-helper failures.
            public sealed record Anchor([property: Required] Guid AnchorId);

            {{declarations}}

            public sealed class ProbeJson : JsonSerializerContext
            {
                public ProbeJson() : base(null) { }

                public static ProbeJson Default { get; } = new();

                protected override JsonSerializerOptions?
                    GeneratedSerializerOptions => null;

                public override JsonTypeInfo? GetTypeInfo(Type type) => null;

                public JsonTypeInfo<{{bodyType}}> {{jsonMember}} =>
                    throw new NotSupportedException();
            }

            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<IResult> Create({{bodyType}} body) =>
                    Task.FromResult<IResult>(Results.NoContent());
            }
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "RequiredBodyRoundTwo", source, references);

        AssertClean(compilation.GetDiagnostics());

        return GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new ValidationGenerator());
    }

    private static void AssertClean(IEnumerable<Diagnostic> diagnostics)
    {
        var errors = diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.True(errors.Length == 0,
            string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
    }
}
