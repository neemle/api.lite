using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 3")]
public sealed class NullableRouteBoundReviewTests
{
    [Fact]
    public async Task An_omitted_optional_integer_is_not_compared_to_its_minimum()
    {
        var source = ArgumentHost.Source.Replace(
            "Maybe(int? number)",
            "Maybe([ApiParam(\"number\", Minimum = 1)] int? number)",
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
            assembly, "RoutesController_Maybe");

        Assert.NotNull(method);

        async Task<(CallResult Result, OperationScript Script)> Invoke(
            string? value)
        {
            var script = new OperationScript();
            var context = OperationCallFixture.Context(
                script, ArgumentRun.User);

            var values = new Dictionary<string, StringValues>();
            if (value is not null)
                values.Add("number", new StringValues(value));

            var request = new OperationRequest(values, null);

            var result = await (Task<CallResult>)method.Invoke(
                null,
                [context, request, CancellationToken.None])!;

            return (result, script);
        }

        var valid = await Invoke("1");
        Assert.Equal(CallStatus.Ok, valid.Result.Status);
        Assert.Contains("args 1", valid.Script.Log);

        var invalid = await Invoke("0");
        Assert.Equal(CallStatus.BadRequest, invalid.Result.Status);
        Assert.DoesNotContain("action", invalid.Script.Log);

        var absent = await Invoke(null);
        Assert.Equal(CallStatus.Ok, absent.Result.Status);
        Assert.Contains("args null", absent.Script.Log);
    }
}
