// Provenance: APIL-60, DEV round 1 (companion row of ProjectReferenceValidatorAttackTests, FULL round 1, F1): a body
// type declared in the compilation's own source keeps its validator overload and its endpoint call, so the assembly
// check that stops a call for a referenced body does not also stop it for a source body.
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SourceBodyValidatorCallTests
{
    [Fact]
    public void A_source_body_with_a_string_rule_gets_its_overload_and_its_call()
    {
        var compilation = GeneratorCompileHarness.Compile("Consumer", """
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed record Payload([property: Required] string Name, [property: Required] Guid Id);
            [ApiController("probe")]
            public sealed class Controller
            {
                [Post("")]
                public Task<Outcome<int>> Create(Payload body) => Task.FromResult(Outcome<int>.Ok(1));
            }
            """, GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString()));
        var validators = GeneratorCompileHarness.Flat(run.Text("ApiLite.Validators.g.cs"));
        Assert.Contains("Name is required", validators, StringComparison.Ordinal);
        Assert.Contains("Id is required", validators, StringComparison.Ordinal);
        Assert.Contains("Neemle.ApiLite.Validation.GeneratedValidation.Validate(",
            GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs")), StringComparison.Ordinal);
    }
}
