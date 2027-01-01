using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 1")]
public sealed class RequiredCatchAllReviewTests
{
    [Fact]
    public async Task A_required_catch_all_cannot_reach_the_action_empty()
    {
        IRouteConstraint constraint = new RequiredRouteConstraint();
        Assert.False(constraint.Match(
            new DefaultHttpContext(), null!, "path",
            new RouteValueDictionary(), RouteDirection.IncomingRequest));

        var source = ArgumentHost.Source.Replace(
            "files/{**path}", "files/{**path:required}",
            StringComparison.Ordinal);
        var run = OperationCallFixture.Generate(
            source, BuildProperties.None, new ProtocolGenerator(),
            new JsonCodecGenerator(), new ApiGenerator());

        if (run.Diagnostics.Any(d => d.Id == "APILITE069"
            && d.GetMessage().Contains("Files", StringComparison.Ordinal)))
            return;

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratedFixture.Load(run);
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var result = await OperationCallFixture.Call(
            assembly, "RoutesController_Files", context);

        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.DoesNotContain("action", script.Log);
    }
}
