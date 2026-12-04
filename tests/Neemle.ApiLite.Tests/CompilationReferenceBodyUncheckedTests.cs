using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Increment 2 merge (APIL-60): a body type that comes from a CompilationReference (a project reference) has source
// locations but belongs to another assembly. The generated validators are internal to each assembly, so this
// compilation writes no validator for it and the endpoint makes no Validate call for it; APILITE030 must report the
// body as unchecked, with the reason "declared in a referenced assembly". Both halves read the compilation's own
// assembly: the call and the report cannot disagree.
[Trait("Layer", "Unit")]
public sealed class CompilationReferenceBodyUncheckedTests
{
    private const string SourcePath = "/proj/Probe.cs";

    private const string ContractsSource = """
        using System;
        using Neemle.ApiLite.Validation;

        namespace Contracts;

        public sealed record Named([property: Required] string Name);
        public sealed record Identified([property: Required] Guid Id);
        """;

    private const string ConsumerSource = """
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Anchor([property: Required] Guid AnchorId);

        public sealed class ProbeJson : JsonSerializerContext
        {
            public ProbeJson() : base(null) { }

            public static ProbeJson Default { get; } = new();

            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override JsonTypeInfo? GetTypeInfo(Type type) => null;

            public JsonTypeInfo<Contracts.Named> Named => throw new NotSupportedException();

            public JsonTypeInfo<Contracts.Identified> Identified => throw new NotSupportedException();
        }

        [ApiController("probe")]
        public sealed class ProbeController
        {
            [Post("named")]
            public Task<IResult> ByName(
                Contracts.Named body) =>
                Task.FromResult<IResult>(Results.NoContent());

            [Post("identified")]
            public Task<IResult> ById(
                Contracts.Identified body) =>
                Task.FromResult<IResult>(Results.NoContent());
        }
        """;

    private static MetadataReference[] References() =>
        GeneratorCompileHarness.PlatformReferencesWith(
            [typeof(ApiControllerAttribute).Assembly.Location,
             typeof(CompilationReferenceBodyUncheckedTests).Assembly.Location]);

    private static GeneratorCompileHarness.Outcome Run()
    {
        var contracts = GeneratorCompileHarness.Compile("CompilationReferenceContracts", ContractsSource, References());
        // A CompilationReference keeps the declarations of the contracts in source form, as a project reference does.
        var reference = contracts.ToMetadataReference();
        Assert.IsAssignableFrom<CompilationReference>(reference);
        var consumer = GeneratorCompileHarness.Compile(
            "CompilationReferenceConsumer",
            [GeneratorCompileHarness.Parse(ConsumerSource, null, SourcePath)],
            [.. References(), reference]);
        return GeneratorCompileHarness.Run(consumer, new ApiGenerator(), new ValidationGenerator());
    }

    [Fact(DisplayName = "a body from a project reference gets no validator and APILITE030 reports it, once per body")]
    public void A_project_reference_body_is_unchecked_and_reported()
    {
        var run = Run();
        var problems = new List<string>();

        var contracts = run.Output.GetTypeByMetadataName("Contracts.Named")!;
        if (!contracts.Locations.Any(l => l.IsInSource))
            problems.Add("the fixture is not a CompilationReference body: Contracts.Named has no source location");

        if (run.Text("ApiLite.Validators.g.cs").Contains("Contracts.", StringComparison.Ordinal))
            problems.Add("a validator was written for a type of the referenced project");
        if (run.Text("ApiLite.Endpoints.g.cs").Contains("GeneratedValidation.Validate(", StringComparison.Ordinal))
            problems.Add("the endpoint calls Validate for a body that no validator covers");

        var reports = run.Diagnostics.Where(d => d.Id == "APILITE030" && !d.IsSuppressed).ToArray();
        foreach (var type in new[] { "Contracts.Named", "Contracts.Identified" })
        {
            var mine = reports.Where(d => d.GetMessage().Contains($"has type '{type}'", StringComparison.Ordinal))
                .ToArray();
            if (mine.Length != 1)
                problems.Add($"{type}: {mine.Length} APILITE030 report(s), expected exactly one");
            else if (!mine[0].GetMessage().Contains("because it is declared in a referenced assembly",
                         StringComparison.Ordinal))
                problems.Add($"{type}: wrong reason: {mine[0].GetMessage()}");
            else if (mine[0].Location.SourceTree?.FilePath != SourcePath)
                problems.Add($"{type}: not reported at the body parameter: {mine[0].Location.GetLineSpan()}");
        }
        if (reports.Length != 2) problems.Add($"{reports.Length} APILITE030 report(s) in all, expected two");

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
