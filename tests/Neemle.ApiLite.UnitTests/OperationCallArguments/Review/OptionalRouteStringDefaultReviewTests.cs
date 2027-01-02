using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 17")]
public sealed class OptionalRouteStringDefaultReviewTests
{
    private const string Source = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Shop
        {
            [ApiController("reports")]
            public sealed class Reports
            {
                [Grpc]
                [Get("summary/{organization?}")]
                public Task<Outcome<int>> Summary(
                    [ApiParam("organization", MinLength = 3)] string organization = "me")
                {
                    OperationScript.Current.Log.Add("args " + organization);
                    return OperationScript.Current.Answer(1);
                }
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = OperationCallFixture.Generate(
            Source, BuildProperties.None,
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    });

    [Theory]
    [InlineData(null, "me")]
    [InlineData("acme", "acme")]
    public async Task Rest_uses_the_default_only_when_omitted(
        string? sent, string expected)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        if (sent is not null)
            context.Request.RouteValues["organization"] = sent;

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/summary/{organization?}", context);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(["args " + expected, "action"], script.Log);
    }

    [Theory]
    [InlineData(null, "me")]
    [InlineData("acme", "acme")]
    public async Task The_call_uses_the_default_only_when_omitted(
        string? sent, string expected)
    {
        var (result, script) = await Call(sent);

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["args " + expected, "action"], script.Log);
    }

    [Theory]
    [InlineData("me")]
    [InlineData("ab")]
    public async Task Explicit_short_codes_are_refused_on_both_surfaces(
        string sent)
    {
        var rest = new OperationScript();
        var context = OperationCallFixture.Context(rest, ArgumentRun.User);
        context.Request.RouteValues["organization"] = sent;

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/summary/{organization?}", context);
        var (result, call) = await Call(sent);

        Assert.Equal(400, response.StatusCode);
        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Equal("organization must be at least 3 characters", result.Text);
        Assert.Empty(rest.Log);
        Assert.Empty(call.Log);
    }

    private static async Task<(CallResult Result, OperationScript Script)> Call(
        string? sent)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var values = new Dictionary<string, StringValues>();
        if (sent is not null)
            values.Add("organization", sent);

        var method = OperationCallFixture.Find(Built.Value, "Reports_Summary");
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;

        return (result, script);
    }
}
