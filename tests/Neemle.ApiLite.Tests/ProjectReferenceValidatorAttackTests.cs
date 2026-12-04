// Provenance: item APIL-60, pass FULL, round 1
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProjectReferenceValidatorAttackTests
{
    [Fact]
    public void Referenced_source_body_has_no_unbound_validator_call()
    {
        var references = GeneratorCompileHarness.PlatformReferences();
        var contracts = GeneratorCompileHarness.Compile("Contracts", """
            using System;
            using Neemle.ApiLite.Validation;
            namespace Contracts;
            public sealed record Payload([property: Required] Guid Id);
            """, references);
        Assert.Empty(contracts.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var consumer = GeneratorCompileHarness.Compile("Consumer", """
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed record Anchor([property: Required] Guid Id);
            [ApiController("probe")]
            public sealed class Controller
            {
                [Post("")]
                public Task<Outcome<int>> Create(Contracts.Payload body) =>
                    Task.FromResult(Outcome<int>.Ok(1));
            }
            """, references.Append(contracts.ToMetadataReference()));
        Assert.Empty(consumer.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains(
            consumer.GetTypeByMetadataName("Contracts.Payload")!.Locations,
            l => l.IsInSource);

        var run = GeneratorCompileHarness.Run(
            consumer, new ApiGenerator(), new ValidationGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString()));
    }
}
