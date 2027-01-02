using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 1")]
public sealed class DecimalConstraintReviewTests
{
    [Fact]
    public async Task Exponent_notation_cannot_escape_the_decimal_route_constraint()
    {
        const string value = "1e2";
        IRouteConstraint constraint = new DecimalRouteConstraint();
        var values = new RouteValueDictionary { ["m"] = value };
        var routed = constraint.Match(
            new DefaultHttpContext(), null!, "m", values,
            RouteDirection.IncomingRequest);

        Assert.False(routed);

        var request = ArgumentCases.Of("RoutesController_Numbers")
            .Set("m", value);
        var call = await ArgumentRun.Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Null(call.Arguments);
    }
}
