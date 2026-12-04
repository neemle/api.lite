// Provenance: APIL-7 FULL round 1 (reviewer-proposed, placed unchanged).
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UncheckedBodySameRouteAttackTests
{
    [Fact]
    public void One_body_parameter_and_route_get_one_warning_across_verbs()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            public sealed record Payload<T>(
                [property: Required] string Name);

            [ApiController]
            public sealed class ProbeController
            {
                [Post("/same")]
                [Put("/same")]
                public Task<IResult> Create(Payload<int> body) =>
                    Task.FromResult<IResult>(Results.NoContent());
            }
            """;

        var references = GeneratorCompileHarness.PlatformReferencesWith(
        [
            typeof(ApiControllerAttribute).Assembly.Location,
            typeof(UncheckedBodySameRouteAttackTests).Assembly.Location
        ]);

        var input = GeneratorCompileHarness.Compile(
            "UncheckedBodySameRouteAttack",
            [GeneratorCompileHarness.Parse(source, path: "/proj/Probe.cs")],
            references);

        Assert.DoesNotContain(
            input.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var run = GeneratorCompileHarness.Run(
            input, new ApiGenerator(), new ValidationGenerator());

        Assert.All(run.Result.Results, result =>
            Assert.Null(result.Exception));

        // Current source adds one report per verb: this receives two.
        var report = Assert.Single(run.Diagnostics.Where(d =>
            d.Id == "APILITE030" && !d.IsSuppressed));

        Assert.Contains("route '/same'", report.GetMessage());
        Assert.Equal("/proj/Probe.cs", report.Location.SourceTree!.FilePath);
    }
}
