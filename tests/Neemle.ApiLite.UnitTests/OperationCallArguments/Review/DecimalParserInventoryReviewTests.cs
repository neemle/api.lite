using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 6")]
public sealed class DecimalParserInventoryReviewTests
{
    [Fact]
    public async Task The_optional_decimal_parser_is_exercised_after_routing_accepts()
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop.RoutesController");

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Priced");

        var parameter = action.Params.Single(p => p.Name == "price");

        Assert.Equal("route", parameter.Kind);
        Assert.Equal("decimal", parameter.QueryType);
        Assert.False(parameter.QueryRequired);

        var token = OperationCallRoute.Of(action.Route, parameter.Name);

        Assert.Contains("decimal", token.Constraints);

        var valid = ArgumentCases.Of("RoutesController_Priced");
        const string distinguishing = "1,000";

        Assert.True(Routed(distinguishing));
        Assert.False(ApiParamChecks.IsPadded(distinguishing));
        Assert.False(Parsed(distinguishing));

        var request = valid.Set(parameter.Name, distinguishing);
        var rest = await ArgumentRun.Rest(request);
        var call = await ArgumentRun.Call(request);

        Assert.Equal(CallStatus.BadRequest, rest.Status);
        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(
            "route parameter 'price' must be a valid decimal",
            rest.Text);
        Assert.Equal(rest.Text, call.Text);
        Assert.Null(rest.Arguments);
        Assert.Null(call.Arguments);

        var probes = ArgumentProbes.Of(valid, parameter)
            .SelectMany(probe => probe.Request.Values
                .Where(value => value.Name == parameter.Name)
                .Select(value => value.Value))
            .ToArray();

        Assert.Contains(probes, value =>
            value.Length > 0
            && Routed(value)
            && !ApiParamChecks.IsPadded(value)
            && !Parsed(value));
    }

    private static bool Routed(string value)
    {
        IRouteConstraint constraint =
            new OptionalRouteConstraint(new DecimalRouteConstraint());

        return constraint.Match(
            new DefaultHttpContext(),
            null!,
            "price",
            new RouteValueDictionary { ["price"] = value },
            RouteDirection.IncomingRequest);
    }

    private static bool Parsed(string value) =>
        decimal.TryParse(
            value,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out _);
}
