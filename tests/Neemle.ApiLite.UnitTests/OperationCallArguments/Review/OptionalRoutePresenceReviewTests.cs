using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 2")]
public sealed class OptionalRoutePresenceReviewTests
{
    [Theory]
    [InlineData("RoutesController_Maybe", "number", "int")]
    [InlineData("RoutesController_Priced", "price", "decimal")]
    public async Task An_empty_supplied_value_must_pass_the_inner_route_constraint(
        string action, string name, string kind)
    {
        IRouteConstraint inner = kind == "int"
            ? new IntRouteConstraint()
            : new DecimalRouteConstraint();
        IRouteConstraint constraint = new OptionalRouteConstraint(inner);
        var context = new DefaultHttpContext();
        var absent = new RouteValueDictionary();
        var empty = new RouteValueDictionary { [name] = "" };

        Assert.True(constraint.Match(
            context, null!, name, absent, RouteDirection.IncomingRequest));
        Assert.False(constraint.Match(
            context, null!, name, empty, RouteDirection.IncomingRequest));

        var valid = ArgumentCases.Of(action);
        var omitted = await ArgumentRun.Call(valid.Without(name));
        var supplied = await ArgumentRun.Call(valid.Set(name, ""));

        Assert.Equal(CallStatus.Ok, omitted.Status);
        Assert.Equal("args null", omitted.Arguments);
        Assert.Equal(CallStatus.BadRequest, supplied.Status);
        Assert.Equal(
            "route parameter '" + name + "' must be a valid " + kind,
            supplied.Text);
        Assert.Null(supplied.Arguments);
        Assert.DoesNotContain("controller", supplied.Log);
    }
}
