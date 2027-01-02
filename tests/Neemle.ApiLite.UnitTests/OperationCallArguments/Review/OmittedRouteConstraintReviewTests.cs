using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 11")]
public sealed class OmittedRouteConstraintReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: ApiLiteModel("projectId", typeof(int), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Project))]

        namespace Shop
        {
            public sealed class Access(OperationScript script)
            {
                public Task<bool> Project(Guid caller, int id)
                {
                    script.Log.Add("reach " + id);
                    return Task.FromResult(true);
                }
            }

            [Authorize]
            [ApiController("reports")]
            public sealed class Reports
            {
                [Grpc]
                [Get("region/{region?}")]
                public Task<Outcome<int>> Region(
                    [ApiParam("region", MinLength = 2)] string region = "")
                {
                    OperationScript.Current.Log.Add("region '" + region + "'");
                    return OperationScript.Current.Answer(1);
                }

                [Grpc]
                [Get("project/{projectId?}")]
                public Task<Outcome<int>> Project(
                    [ApiParam("project", Minimum = 1)] int projectId = 0)
                {
                    OperationScript.Current.Log.Add("project " + projectId);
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
    [InlineData("Region", "region/{region?}", "region ''|action")]
    [InlineData("Project", "project/{projectId?}", "reach 0|project 0|action")]
    public async Task An_omitted_route_argument_takes_its_unchecked_default(
        string action, string route, string expected)
    {
        var restScript = new OperationScript();
        var restContext = OperationCallFixture.Context(
            restScript, ArgumentRun.User,
            services => services.AddSingleton(Built.Value.GetType("Shop.Access", true)!));

        var rest = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/" + route, restContext);

        var callScript = new OperationScript();
        var callContext = OperationCallFixture.Context(
            callScript, ArgumentRun.User,
            services => services.AddSingleton(Built.Value.GetType("Shop.Access", true)!));

        var call = await OperationCallFixture.Call(
            Built.Value, "Reports_" + action, callContext);

        Assert.Equal(200, rest.StatusCode);
        Assert.Equal(CallStatus.Ok, call.Status);
        Assert.Equal(expected.Split('|'), restScript.Log);
        Assert.Equal(expected.Split('|'), callScript.Log);
    }

    [Theory]
    [InlineData("Region", "region/{region?}", "region", "x")]
    [InlineData("Project", "project/{projectId?}", "projectId", "0")]
    public async Task A_supplied_value_is_still_checked(
        string action, string route, string name, string value)
    {
        var restScript = new OperationScript();
        var restContext = OperationCallFixture.Context(
            restScript, ArgumentRun.User,
            services => services.AddSingleton(Built.Value.GetType("Shop.Access", true)!));
        restContext.Request.RouteValues[name] = value;

        var rest = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/" + route, restContext);

        var callScript = new OperationScript();
        var callContext = OperationCallFixture.Context(
            callScript, ArgumentRun.User,
            services => services.AddSingleton(Built.Value.GetType("Shop.Access", true)!));

        var method = OperationCallFixture.Find(Built.Value, "Reports_" + action);
        Assert.NotNull(method);
        var values = new Dictionary<string, StringValues> { [name] = value };

        var call = await (Task<CallResult>)method.Invoke(
            null, [callContext, new OperationRequest(values, null), CancellationToken.None])!;

        Assert.Equal(400, rest.StatusCode);
        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Empty(restScript.Log);
        Assert.Empty(callScript.Log);
    }
}
