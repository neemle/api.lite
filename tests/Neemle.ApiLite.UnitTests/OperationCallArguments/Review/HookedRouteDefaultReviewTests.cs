using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 10")]
public sealed class HookedRouteDefaultReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: ApiLiteModel("projectId", typeof(int), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Project))]
        [assembly: ApiLiteFacts(typeof(Shop.Facts))]

        namespace Shop
        {
            public sealed class Facts
            {
                private static readonly object Key = new();

                public int? ProjectId { get; set; }

                public static Facts Of(HttpContext ctx)
                {
                    if (ctx.Items.TryGetValue(Key, out var value) && value is Facts facts)
                        return facts;
                    var created = new Facts();
                    ctx.Items[Key] = created;
                    return created;
                }
            }

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> Project(Guid caller, int id)
                {
                    script.Log.Add("reach " + id);
                    return Task.FromResult(verdicts.Grants("reach"));
                }
            }

            public sealed class Stage(OperationScript script) : IAdmissionStage
            {
                public ValueTask<bool> AdmitAsync(HttpContext ctx)
                {
                    script.Log.Add("stage " + Facts.Of(ctx).ProjectId);
                    return ValueTask.FromResult(true);
                }
            }

            [Authorize]
            [ApiController("reports")]
            public sealed class Reports
            {
                [Grpc]
                [Get("dashboard/{projectId?}")]
                public Task<Outcome<int>> Dashboard(int projectId = 5)
                {
                    OperationScript.Current.Log.Add("args " + projectId);
                    return OperationScript.Current.Answer(projectId);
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

    private static (OperationScript Script, DefaultHttpContext Context) Create(bool denied)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        if (denied) verdicts.Refused.Add("reach");

        var context = OperationCallFixture.Context(
            script, ArgumentRun.User, services => services
                .AddSingleton(verdicts)
                .AddSingleton(Built.Value.GetType("Shop.Access", true)!)
                .AddSingleton(typeof(IAdmissionStage), Built.Value.GetType("Shop.Stage", true)!));

        return (script, context);
    }

    private static async Task<CallResult> Call(DefaultHttpContext context, string? sent)
    {
        var values = new System.Collections.Generic.Dictionary<string, StringValues>();
        if (sent is not null) values.Add("projectId", sent);

        var method = OperationCallFixture.Find(Built.Value, "Reports_Dashboard");
        Assert.NotNull(method);

        return await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;
    }

    [Theory]
    [InlineData(null, "5")]
    [InlineData("9", "9")]
    public async Task Gate_facts_and_action_share_the_effective_id(string? sent, string expected)
    {
        var rest = Create(false);
        if (sent is not null) rest.Context.Request.RouteValues["projectId"] = sent;

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/dashboard/{projectId?}", rest.Context);

        var call = Create(false);
        var result = await Call(call.Context, sent);

        string[] log = ["reach " + expected, "stage " + expected, "args " + expected, "action"];
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(log, rest.Script.Log);
        Assert.Equal(log, call.Script.Log);
    }

    [Fact]
    public async Task Denial_is_asked_about_the_default_id()
    {
        var rest = Create(true);
        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/dashboard/{projectId?}", rest.Context);

        var call = Create(true);
        var result = await Call(call.Context, null);

        Assert.Equal(403, response.StatusCode);
        Assert.Equal(CallStatus.Forbidden, result.Status);
        Assert.Equal(["reach 5"], rest.Script.Log);
        Assert.Equal(["reach 5"], call.Script.Log);
    }

    [Fact]
    public async Task A_malformed_id_never_falls_back_to_the_default()
    {
        var rest = Create(false);
        rest.Context.Request.RouteValues["projectId"] = "bad";

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/dashboard/{projectId?}", rest.Context);

        var call = Create(false);
        var result = await Call(call.Context, "bad");

        Assert.Equal(400, response.StatusCode);
        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Empty(rest.Script.Log);
        Assert.Empty(call.Script.Log);
    }
}
