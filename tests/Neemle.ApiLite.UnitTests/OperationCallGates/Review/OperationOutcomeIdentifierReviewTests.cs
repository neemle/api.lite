using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-238 FULL 4")]
public sealed class OperationOutcomeIdentifierReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel(
            "o", typeof(Guid), typeof(Shop.OrderAccess),
            Reach = nameof(Shop.OrderAccess.Reach))]

        namespace Shop
        {
            public sealed class OrderAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) =>
                    Task.FromResult(true);
            }

            [Authorize]
            [ApiController("orders")]
            public sealed class OrdersController
            {
                [Grpc]
                [Get("{o}")]
                public Task<Outcome<int>> Details() =>
                    Task.FromResult(Outcome<int>.Ok(1));
            }
        }
        """;

    [Fact(DisplayName = "An order identifier can coexist with the action outcome")]
    public void Order_identifier_does_not_shadow_the_outcome()
    {
        var run = OperationCallFixture.Generate(
            Source,
            OperationCallFixture.Properties("none", "none"),
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        EndpointRuntimeHarness.AssertNoErrors(
            "generator", run.Diagnostics);

        var operation = run.Result.Results
            .SelectMany(result => result.GeneratedSources)
            .Single(source => source.HintName.StartsWith(
                OperationCallFixture.Prefix,
                StringComparison.Ordinal));

        var errors = run.Output.GetDiagnostics()
            .Where(diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error
                && diagnostic.Location.SourceTree == operation.SyntaxTree)
            .ToArray();

        Assert.Empty(errors);
    }
}
