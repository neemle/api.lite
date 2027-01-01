using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 5")]
public sealed class OptionalRequiredRouteReviewTests
{
    [Fact]
    public async Task An_optional_required_token_refuses_supplied_empty_text()
    {
        const string route = "optional/{id:required?}";

        var parameter = RoutePatternFactory.Parse(route)
            .GetParameter("id");

        Assert.NotNull(parameter);
        Assert.True(parameter.IsOptional);
        Assert.Contains(parameter.ParameterPolicies,
            policy => policy.Content == "required");

        IRouteConstraint constraint =
            new OptionalRouteConstraint(new RequiredRouteConstraint());

        var routingContext = new DefaultHttpContext();

        Assert.True(constraint.Match(
            routingContext,
            null!,
            "id",
            new RouteValueDictionary(),
            RouteDirection.IncomingRequest));

        Assert.True(constraint.Match(
            routingContext,
            null!,
            "id",
            new RouteValueDictionary { ["id"] = "one" },
            RouteDirection.IncomingRequest));

        Assert.False(constraint.Match(
            routingContext,
            null!,
            "id",
            new RouteValueDictionary { ["id"] = "" },
            RouteDirection.IncomingRequest));

        var source = ArgumentHost.Source.Replace(
            "optional/{id?}",
            route,
            StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        var assembly = GeneratedFixture.Load(run);
        var method = OperationCallFixture.Find(
            assembly, "RoutesController_Optional");

        Assert.NotNull(method);

        foreach (var value in new string?[] { null, "one", "" })
        {
            var script = new OperationScript();
            var context = OperationCallFixture.Context(
                script, ArgumentRun.User);

            var values = new Dictionary<string, StringValues>(
                StringComparer.Ordinal);

            if (value is not null)
                values.Add("id", new StringValues(value));

            var request = new OperationRequest(values, null);

            var result = await (Task<CallResult>)method.Invoke(
                null,
                [context, request, CancellationToken.None])!;

            if (value == "")
            {
                Assert.Equal(CallStatus.BadRequest, result.Status);
                Assert.Equal(
                    "route parameter 'id' is required",
                    result.Text);
                Assert.DoesNotContain("controller", script.Log);
                Assert.DoesNotContain("action", script.Log);
            }
            else
            {
                Assert.Equal(CallStatus.Ok, result.Status);
                Assert.Contains(
                    value is null ? "args ''" : "args 'one'",
                    script.Log);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Optional_routes_that_disagree_on_empty_text_are_refused(
        bool constrainedFirst)
    {
        var routes = constrainedFirst
            ? "[Get(\"current/{id:required?}\")] [Put(\"legacy/{id?}\")]"
            : "[Get(\"legacy/{id?}\")] [Put(\"current/{id:required?}\")]";

        var source = ArgumentHost.Source.Replace(
            "[Get(\"optional/{id?}\")]",
            routes,
            StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        Assert.Contains(run.Diagnostics, diagnostic =>
            diagnostic.Id == "APILITE069"
            && diagnostic.GetMessage().Contains(
                "Optional", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains(
                "differently", StringComparison.Ordinal));

        Assert.DoesNotContain(OperationCallFixture.Files(run),
            name => name.StartsWith(
                "RoutesController_Optional_",
                StringComparison.Ordinal));
    }
}
