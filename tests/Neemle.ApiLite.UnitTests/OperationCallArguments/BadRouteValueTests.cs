using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class BadRouteValueTests
{
    private const string Id = "33333333-3333-3333-3333-333333333333";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "bad.read")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.Tenant))]
        [assembly: ApiLiteModel("jobId", typeof(int), typeof(Shop.Access), Reach = nameof(Shop.Access.Job))]
        [assembly: ApiLiteFacts(typeof(Shop.Facts))]

        namespace Shop
        {
            public sealed class Facts
            {
                private static readonly object Key = new();

                public Guid? TenantId { get; set; }
                public int? JobId { get; set; }

                public static Facts Of(HttpContext ctx)
                {
                    if (ctx.Items.TryGetValue(Key, out var stored) && stored is Facts facts) return facts;
                    var fresh = new Facts();
                    ctx.Items[Key] = fresh;
                    return fresh;
                }
            }

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> Tenant(Guid caller, Guid id) => Ask("reach " + id);
                public Task<bool> Job(Guid caller, int id) => Ask("reach " + id);

                private Task<bool> Ask(string asked)
                {
                    script.Log.Add(asked);
                    return Task.FromResult(verdicts.Grants("reach"));
                }
            }

            public sealed class Authorizer(OperationScript script, GateVerdicts verdicts) : IAuthorizer
            {
                public Task<bool> HasPermissionAsync(string userId, string permission)
                {
                    script.Log.Add("authorizer");
                    return Task.FromResult(verdicts.Grants("authorizer"));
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
            [ApiController("bad")]
            public sealed class Bad
            {
                private static Task<Outcome<int>> Ran(object value)
                {
                    OperationScript.Current.Log.Add("args " + value);
                    return OperationScript.Current.Answer(1);
                }

                [Grpc] [RequirePermission("bad.read")] [Get("number/{number}")]
                public Task<Outcome<int>> Number(long number, int size = 1) => Ran(number);

                [Grpc] [RequirePermission("bad.read")] [Get("limited/{limit}")]
                public Task<Outcome<int>> Limited([ApiParam("limit", Minimum = 3)] int limit) => Ran(limit);

                [Grpc] [RequirePermission("bad.read")] [Get("key/{key}")]
                public Task<Outcome<int>> Keyed([ApiParam("key", MinLength = 3)] string key) => Ran(key);

                [Grpc] [Get("t/{tenantId}/items/{item}")]
                public Task<Outcome<int>> Item(Guid tenantId, Guid item) => Ran(item);

                [Grpc] [Get("j/{jobId}")]
                public Task<Outcome<int>> Job([ApiParam("job", Minimum = 3)] int jobId) => Ran(jobId);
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

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a route value that cannot be read or breaks its rule answers 400 "
        + "before any permission is asked, on REST and on the call")]
    [InlineData("Number", "number/{number}", "number=x", "route parameter 'number' must be a valid long")]
    [InlineData("Limited", "limited/{limit}", "limit=1", "limit must be at least 3")]
    [InlineData("Keyed", "key/{key}", "key=ab", "key must be at least 3 characters")]
    [InlineData("Item", "t/{tenantId}/items/{item}", "tenantId=" + Id + "&item=x",
        "route parameter 'item' must be a valid guid")]
    [InlineData("Job", "j/{jobId}", "jobId=1", "jobId must be at least 3")]
    [InlineData("Job", "j/{jobId}", "jobId=x", "route parameter 'jobId' must be a valid int")]
    public async Task A_bad_route_value(string action, string route, string sent, string text)
    {
        var rest = await Rest(route, sent, "reach,authorizer");
        var call = await Call(action, sent, "reach,authorizer");

        Assert.Equal(400, rest.Status);
        using var answer = JsonDocument.Parse(rest.Body);
        Assert.Equal(text, answer.RootElement.GetProperty("error").GetString());
        Assert.Equal(CallStatus.BadRequest, call.Result.Status);
        Assert.Equal(text, call.Result.Text);
        Assert.Empty(rest.Log);
        Assert.Empty(call.Log);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a refused permission still answers before a query value is judged")]
    [InlineData("Number", "number/{number}", "number=5&size=x")]
    public async Task A_bad_query_value(string action, string route, string sent)
    {
        var rest = await Rest(route, sent, "authorizer");
        var call = await Call(action, sent, "authorizer");

        Assert.Equal(403, rest.Status);
        Assert.Equal(CallStatus.Forbidden, call.Result.Status);
        Assert.Equal(["stage", "authorizer"], rest.Log);
        Assert.Equal(["stage", "authorizer"], call.Log);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a caller who is not authenticated learns nothing about a route value")]
    [InlineData("Number", "number/{number}", "number=x")]
    [InlineData("Job", "j/{jobId}", "jobId=1")]
    public async Task Authentication_stays_first(string action, string route, string sent)
    {
        var rest = await Rest(route, sent, "", user: null);
        var call = await Call(action, sent, "", user: null);

        Assert.Equal(401, rest.Status);
        Assert.Equal(CallStatus.Unauthenticated, call.Result.Status);
    }

    [Theory(DisplayName = "[APIL-240 AC4] a good route value is asked about and reaches the action")]
    [InlineData("Number", "number/{number}", "number=5", "stage|authorizer|args 5|action")]
    [InlineData("Job", "j/{jobId}", "jobId=5", "reach 5|stage|args 5|action")]
    [InlineData("Keyed", "key/{key}", "key=abc", "stage|authorizer|args abc|action")]
    [InlineData("Item", "t/{tenantId}/items/{item}", "tenantId=" + Id + "&item=" + Id,
        "reach " + Id + "|stage|args " + Id + "|action")]
    public async Task A_good_route_value(string action, string route, string sent, string log)
    {
        var rest = await Rest(route, sent, "");
        var call = await Call(action, sent, "");

        Assert.Equal(200, rest.Status);
        Assert.Equal(CallStatus.Ok, call.Result.Status);
        Assert.Equal(log.Split('|'), rest.Log);
        Assert.Equal(log.Split('|'), call.Log);
    }

    private static Dictionary<string, StringValues> Values(string sent) =>
        sent.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .ToDictionary(x => x[0], x => new StringValues(x[1]), StringComparer.OrdinalIgnoreCase);

    private static (OperationScript, DefaultHttpContext) Context(string refused, string? user)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        verdicts.Refused.UnionWith(refused.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Type Host(string name) => Built.Value.GetType("Shop." + name, true)!;
        var context = OperationCallFixture.Context(script, user, services => services
            .AddSingleton(verdicts)
            .AddSingleton(Host("Access"))
            .AddSingleton(typeof(IAuthorizer), Host("Authorizer"))
            .AddSingleton(typeof(IAdmissionStage), Host("Stage")));
        return (script, context);
    }

    private static async Task<(int Status, byte[] Body, IReadOnlyList<string> Log)> Rest(
        string route, string sent, string refused, string? user = ArgumentRun.User)
    {
        var (script, context) = Context(refused, user);
        var values = Values(sent);
        foreach (var (name, value) in values.Where(x => route.Contains("{" + x.Key, StringComparison.Ordinal)).ToList())
        {
            context.Request.RouteValues[name] = value.ToString();
            values.Remove(name);
        }

        context.Request.Query = new QueryCollection(values);
        var answer = await OperationCallFixture.Rest(Built.Value, "/api/v1/bad/" + route, context);
        return (answer.StatusCode, answer.Body, script.Log);
    }

    private static async Task<(CallResult Result, IReadOnlyList<string> Log)> Call(
        string action, string sent, string refused, string? user = ArgumentRun.User)
    {
        var (script, context) = Context(refused, user);
        var method = OperationCallFixture.Find(Built.Value, "Bad_" + action);
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(Values(sent), null), CancellationToken.None])!;

        return (result, script.Log);
    }
}
