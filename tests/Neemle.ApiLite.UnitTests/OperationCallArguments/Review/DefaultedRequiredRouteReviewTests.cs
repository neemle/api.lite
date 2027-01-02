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
[Trait("Review", "APIL-240 FULL 3")]
public sealed class DefaultedRequiredRouteReviewTests
{
    [Fact]
    public async Task A_default_does_not_remove_the_required_constraint()
    {
        const string route = "pages/{page:int=7}/{lang:required=en}";

        var parameter = RoutePatternFactory.Parse(route)
            .GetParameter("lang");

        Assert.NotNull(parameter);
        Assert.Equal("en", parameter.Default);
        Assert.Contains(parameter.ParameterPolicies,
            policy => policy.Content == "required");

        IRouteConstraint constraint = new RequiredRouteConstraint();

        Assert.True(constraint.Match(
            new DefaultHttpContext(),
            null!,
            "lang",
            new RouteValueDictionary { ["lang"] = "en" },
            RouteDirection.IncomingRequest));

        Assert.False(constraint.Match(
            new DefaultHttpContext(),
            null!,
            "lang",
            new RouteValueDictionary { ["lang"] = "" },
            RouteDirection.IncomingRequest));

        var source = ArgumentHost.Source.Replace(
            "pages/{page:int=7}/{lang=en}",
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
            assembly, "RoutesController_Pages");

        Assert.NotNull(method);

        var omittedScript = new OperationScript();
        var omittedContext = OperationCallFixture.Context(
            omittedScript, ArgumentRun.User);

        var omitted = await OperationCallFixture.Call(
            assembly, "RoutesController_Pages", omittedContext);

        Assert.Equal(CallStatus.Ok, omitted.Status);
        Assert.Contains("args 7|'en'", omittedScript.Log);

        var suppliedScript = new OperationScript();
        var suppliedContext = OperationCallFixture.Context(
            suppliedScript, ArgumentRun.User);

        var request = new OperationRequest(
            new Dictionary<string, StringValues>
            {
                ["lang"] = new StringValues("")
            },
            null);

        var supplied = await (Task<CallResult>)method.Invoke(
            null,
            [suppliedContext, request, CancellationToken.None])!;

        Assert.Equal(CallStatus.BadRequest, supplied.Status);
        Assert.Equal("route parameter 'lang' is required", supplied.Text);
        Assert.DoesNotContain("controller", suppliedScript.Log);
        Assert.DoesNotContain("action", suppliedScript.Log);
    }
}
