using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-238 FULL 1")]
public sealed class OperationIdentifierReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel(
            "request", typeof(Guid), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Reach))]

        namespace Shop
        {
            public sealed class Access
            {
                public Task<bool> Reach(Guid caller, Guid id) =>
                    Task.FromResult(true);
            }

            [Authorize]
            [ApiController("tickets")]
            public sealed class TicketsController
            {
                [Grpc]
                [Get("{request}")]
                public Task<Outcome<int>> Details() =>
                    Task.FromResult(Outcome<int>.Ok(1));
            }
        }
        """;

    [Fact(DisplayName = "A request identifier can be bound without shadowing the call parameter")]
    public void A_request_token_compiles_on_both_surfaces()
    {
        var properties = OperationCallFixture.Properties("none", "none");

        var rest = OperationCallFixture.Generate(
            Source.Replace("[Grpc]", "", StringComparison.Ordinal),
            properties,
            new JsonCodecGenerator(),
            new ApiGenerator());

        EndpointRuntimeHarness.AssertNoErrors(
            "REST generator", rest.Diagnostics);

        Assert.DoesNotContain(
            rest.Output.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var operation = OperationCallFixture.Generate(
            Source,
            properties,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        EndpointRuntimeHarness.AssertNoErrors(
            "operation generator", operation.Diagnostics);

        Assert.Single(OperationCallFixture.Files(operation));

        var errors = operation.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.Empty(errors);
    }
}
