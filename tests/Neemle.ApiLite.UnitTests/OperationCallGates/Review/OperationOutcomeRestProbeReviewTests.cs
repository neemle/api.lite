using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationOutcomeRestProbeReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("o", typeof(Guid), typeof(Shop.OrderAccess), Reach = nameof(Shop.OrderAccess.Reach))]

        namespace Shop
        {
            public sealed class OrderAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            }

            [Authorize]
            [ApiController("orders")]
            public sealed class OrdersController
            {
                [Get("{o}")]
                public Task<Outcome<int>> Details() => Task.FromResult(Outcome<int>.Ok(1));
            }
        }
        """;

    [Fact(DisplayName = "What REST alone does with a model token named o")]
    public void Rest_alone_with_that_token()
    {
        var run = OperationCallFixture.Generate(
            Source, OperationCallFixture.Properties("none", "none"), new JsonCodecGenerator(), new ApiGenerator());

        var errors = run.Output.GetDiagnostics()
            .Where(x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => x.Id + " " + x.GetMessage())
            .ToArray();

        Assert.Empty(errors);
    }
}
