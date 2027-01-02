using System;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 7")]
public sealed class CustomDateOnlyConstraintReviewTests
{
    [Fact]
    public void A_registered_dateonly_constraint_cannot_be_assumed_to_match_the_parser()
    {
        const string value = "2026-01-02";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting(options =>
            options.ConstraintMap["dateonly"] = typeof(CompactDateConstraint));

        using var provider = services.BuildServiceProvider();

        var resolver = provider.GetRequiredService<IInlineConstraintResolver>();
        var constraint = resolver.ResolveConstraint("dateonly");

        Assert.NotNull(constraint);

        Assert.True(constraint.Match(
            new DefaultHttpContext(),
            null!,
            "day",
            new RouteValueDictionary { ["day"] = "20260102" },
            RouteDirection.IncomingRequest));

        Assert.False(constraint.Match(
            new DefaultHttpContext(),
            null!,
            "day",
            new RouteValueDictionary { ["day"] = value },
            RouteDirection.IncomingRequest));

        Assert.True(ApiParamChecks.StatesDate(value));
        Assert.True(DateOnly.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _));

        var source = ArgumentHost.Source.Replace(
            "others/{g:guid}/{b:bool}/{when}/{day}/{s}",
            "others/{g:guid}/{b:bool}/{when}/{day:dateonly}/{s}",
            StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        var controller = run.Output.GetTypeByMetadataName(
            "Shop.RoutesController");

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Others");

        var parameter = action.Params.Single(p => p.Name == "day");

        Assert.Equal("route", parameter.Kind);
        Assert.Equal("dateonly", parameter.QueryType);

        Assert.Contains(run.Diagnostics, diagnostic =>
            diagnostic.Id == "APILITE069"
            && diagnostic.GetMessage().Contains(
                "Others", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains(
                "dateonly", StringComparison.Ordinal));

        Assert.DoesNotContain(OperationCallFixture.Files(run), name =>
            name.StartsWith(
                "RoutesController_Others_",
                StringComparison.Ordinal));
    }

    public sealed class CompactDateConstraint : IRouteConstraint
    {
        public bool Match(
            HttpContext? httpContext,
            IRouter? route,
            string routeKey,
            RouteValueDictionary values,
            RouteDirection routeDirection) =>
            values.TryGetValue(routeKey, out var value)
            && DateOnly.TryParseExact(
                value?.ToString(),
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _);
    }
}
