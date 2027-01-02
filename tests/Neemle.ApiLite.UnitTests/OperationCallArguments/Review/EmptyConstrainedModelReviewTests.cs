using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 12")]
public sealed class EmptyConstrainedModelReviewTests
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

        namespace Shop
        {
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
                    script.Log.Add("stage");
                    return ValueTask.FromResult(true);
                }
            }

            [Authorize]
            [ApiController("reports")]
            public sealed class Reports
            {
                [Grpc]
                [Get("dashboard/{projectId:int?}")]
                public Task<Outcome<int>> Dashboard(int projectId = 5) =>
                    OperationScript.Current.Answer(projectId);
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
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_supplied_empty_constrained_id_is_refused_before_access(bool deny)
    {
        var (result, script) = await Call("", deny);

        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Equal("route parameter 'projectId' must be a valid int", result.Text);
        Assert.Empty(script.Log);
    }

    [Theory]
    [InlineData(null, "5")]
    [InlineData("9", "9")]
    public async Task An_absent_or_valid_id_reaches_the_model(string? sent, string expected)
    {
        var (result, script) = await Call(sent, false);

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["reach " + expected, "stage", "action"], script.Log);
    }

    private static async Task<(CallResult Result, OperationScript Script)> Call(
        string? sent, bool deny)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        if (deny) verdicts.Refused.Add("reach");

        var context = OperationCallFixture.Context(
            script, ArgumentRun.User, services => services
                .AddSingleton(verdicts)
                .AddSingleton(Built.Value.GetType("Shop.Access", true)!)
                .AddSingleton(typeof(IAdmissionStage), Built.Value.GetType("Shop.Stage", true)!));

        var values = new Dictionary<string, StringValues>();
        if (sent is not null) values.Add("projectId", sent);

        var method = OperationCallFixture.Find(Built.Value, "Reports_Dashboard");
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;

        return (result, script);
    }
}
