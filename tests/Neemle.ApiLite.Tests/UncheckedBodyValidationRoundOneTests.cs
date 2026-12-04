// Provenance: APIL-7 FULL round 1.
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class UncheckedBodyValidationRoundOneTests
{
    [Theory]
    [InlineData("class")]
    [InlineData("record")]
    public void Generic_body_with_inherited_rule_reports_warning(string kind)
    {
        var run = Generate($$"""
            public {{kind}} Base
            {
                [Neemle.ApiLite.Validation.Required]
                public Guid Id { get; init; }
            }

            public sealed {{kind}} Payload<T> : Base { }
            """);

        AssertCompiles(run);
        Assert.Single(run.Diagnostics.Where(d => d.Id == "APILITE030"));
    }

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations,
        params IIncrementalGenerator[] additionalGenerators)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[]
            {
                typeof(ApiControllerAttribute).Assembly.Location,
                typeof(UncheckedBodyValidationRoundOneTests).Assembly.Location
            });

        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedRoundOne",
            $$"""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace Probe;

            {{declarations}}

            public sealed class ProbeJson : JsonSerializerContext
            {
                public ProbeJson() : base(null) { }

                public static ProbeJson Default { get; } = new();

                protected override JsonSerializerOptions?
                    GeneratedSerializerOptions => null;

                public override JsonTypeInfo? GetTypeInfo(Type type) => null;

                public JsonTypeInfo<Payload<Guid>> Payload =>
                    throw new NotSupportedException();
            }

            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("")]
                public Task<IResult> Create(Payload<Guid> body) =>
                    Task.FromResult<IResult>(Results.NoContent());
            }
            """,
            references);

        return GeneratorCompileHarness.Run(
            compilation,
            new IIncrementalGenerator[]
            {
                new ApiGenerator(),
                new ValidationGenerator()
            }.Concat(additionalGenerators).ToArray());
    }

    private static void AssertCompiles(GeneratorCompileHarness.Outcome run)
    {
        Assert.DoesNotContain(
            run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(
            run.Output.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);
    }

    private sealed class AddBodyProperty : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(
                context.CompilationProvider,
                static (spc, _) => spc.AddSource(
                    "Payload.Property.g.cs",
                    """
                    namespace Probe;

                    public sealed partial class Payload<T>
                    {
                        [Neemle.ApiLite.Validation.Required]
                        public string Name { get; set; } = "";
                    }
                    """));
        }
    }
}
