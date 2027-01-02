using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredDefaultKeyTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: ApiLiteModel("orgId", typeof(string), typeof(Shop.Access), Reach = nameof(Shop.Access.Org))]

        namespace Shop
        {
            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> Org(Guid caller, string id)
                {
                    script.Log.Add("reach " + id);
                    return Task.FromResult(verdicts.Grants("reach"));
                }
            }

            [Authorize]
            [ApiController("orgs")]
            public sealed class Orgs
            {
                [Grpc] [Get("off")]
                public Task<Outcome<int>> Off(bool off = false)
                {
                    OperationScript.Current.Log.Add("args " + off);
                    return OperationScript.Current.Answer(1);
                }

                [Grpc] [Get("o/{orgId?}")]
                public Task<Outcome<int>> Read(string orgId = "acme")
                {
                    OperationScript.Current.Log.Add("args " + orgId);
                    return OperationScript.Current.Answer(1);
                }
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = OperationCallFixture.Generate(
            Source, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    });

    [Theory(DisplayName = "[APIL-240 AC7] a text model id of the route takes its declared default before the model "
        + "is asked, on REST and on the call")]
    [InlineData(null, "reach acme|args acme|action")]
    [InlineData("zeta", "reach zeta|args zeta|action")]
    public async Task A_text_model_id(string? sent, string log)
    {
        var rest = Context();
        if (sent is not null) rest.Context.Request.RouteValues["orgId"] = sent;

        var answer = await OperationCallFixture.Rest(Built.Value, "/api/v1/orgs/o/{orgId?}", rest.Context);
        var call = Context();
        var result = await Call(call.Context, sent);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(log.Split('|'), rest.Script.Log);
        Assert.Equal(log.Split('|'), call.Script.Log);
    }

    [Fact(DisplayName = "[APIL-240 AC7] an omitted flag that defaults to false is false on REST and on the call")]
    public async Task A_false_default()
    {
        var rest = Context();
        var answer = await OperationCallFixture.Rest(Built.Value, "/api/v1/orgs/off", rest.Context);
        var call = Context();
        var method = OperationCallFixture.Find(Built.Value, "Orgs_Off");
        Assert.NotNull(method);
        var sent = new OperationRequest(new Dictionary<string, StringValues>(), null);
        var result = await (Task<CallResult>)method.Invoke(null, [call.Context, sent, CancellationToken.None])!;

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["args False", "action"], rest.Script.Log);
        Assert.Equal(["args False", "action"], call.Script.Log);
    }

    private static (OperationScript Script, DefaultHttpContext Context) Context()
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User, services => services
            .AddSingleton(new GateVerdicts())
            .AddSingleton(Built.Value.GetType("Shop.Access", true)!));
        return (script, context);
    }

    private static async Task<CallResult> Call(DefaultHttpContext context, string? sent)
    {
        var values = new Dictionary<string, StringValues>();
        if (sent is not null) values.Add("orgId", sent);
        var method = OperationCallFixture.Find(Built.Value, "Orgs_Read");
        Assert.NotNull(method);

        return await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;
    }
}
