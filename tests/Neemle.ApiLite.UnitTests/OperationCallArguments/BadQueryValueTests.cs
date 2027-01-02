using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class BadQueryValueTests
{
    private const string Id = "33333333-3333-3333-3333-333333333333";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "query.read")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.Tenant))]

        namespace Shop
        {
            public sealed record Note(string Text);

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> Tenant(Guid caller, Guid id)
                {
                    script.Log.Add("reach");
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

            [Authorize]
            [ApiController("asked")]
            public sealed class Asked
            {
                private static Task<Outcome<int>> Ran(object? value)
                {
                    OperationScript.Current.Log.Add("args " + value);
                    return OperationScript.Current.Answer(1);
                }

                [Grpc] [RequirePermission("query.read")] [Get("free")]
                public Task<Outcome<int>> Free(int size, [ApiParam("q", MinLength = 2)] string? q = null) =>
                    Ran(size);

                [Grpc] [Get("t/{tenantId}")]
                public Task<Outcome<int>> Reached(Guid tenantId, [ApiParam("page", Minimum = 1)] int page) =>
                    Ran(page);

                [RequirePermission("query.read")] [Post("notes")]
                public Task<Outcome<int>> Write(int size, Note body) => Ran(body.Text);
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

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a query value that fails its parse or its rule answers 400 before any "
        + "permission is asked, on REST and on the call")]
    [InlineData("Free", "free", "size=x", "query parameter 'size' is required and must be a valid int")]
    [InlineData("Free", "free", "", "query parameter 'size' is required and must be a valid int")]
    [InlineData("Free", "free", "size=1&q=a", "q must be at least 2 characters")]
    [InlineData("Free", "free", "size=1&q=ab&q=cd", "more than once")]
    [InlineData("Reached", "t/{tenantId}", "tenantId=" + Id + "&page=0", "page must be at least 1")]
    [InlineData("Reached", "t/{tenantId}", "tenantId=" + Id + "&page=x", "query parameter 'page'")]
    public async Task A_bad_query_value(string action, string route, string sent, string text)
    {
        var rest = await Rest(route, sent, "reach,authorizer");
        var call = await Call(action, sent, "reach,authorizer");

        Assert.Equal(400, rest.Status);
        Assert.Contains(text, rest.Error, StringComparison.Ordinal);
        Assert.Equal(CallStatus.BadRequest, call.Result.Status);
        Assert.Equal(rest.Error, call.Result.Text);
        Assert.Empty(rest.Log);
        Assert.Empty(call.Log);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a caller who is not authenticated learns nothing about a query value")]
    [InlineData("Free", "free", "size=x")]
    [InlineData("Reached", "t/{tenantId}", "tenantId=" + Id + "&page=0")]
    public async Task Authentication_stays_first(string action, string route, string sent)
    {
        var rest = await Rest(route, sent, "", user: null);
        var call = await Call(action, sent, "", user: null);

        Assert.Equal(401, rest.Status);
        Assert.Equal(CallStatus.Unauthenticated, call.Result.Status);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC4] a good query value leaves the refusal to the permission")]
    [InlineData("Free", "free", "size=1", "authorizer")]
    [InlineData("Reached", "t/{tenantId}", "tenantId=" + Id + "&page=2", "reach")]
    public async Task A_good_query_value(string action, string route, string sent, string asked)
    {
        var rest = await Rest(route, sent, asked);
        var call = await Call(action, sent, asked);

        Assert.Equal(403, rest.Status);
        Assert.Equal(CallStatus.Forbidden, call.Result.Status);
        Assert.Equal([asked], rest.Log);
        Assert.Equal([asked], call.Log);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC4] the body is still read and judged after the permission")]
    [InlineData("authorizer", "size=1", "{", 403)]
    [InlineData("", "size=1", "{", 400)]
    [InlineData("authorizer", "size=x", "{", 400)]
    [InlineData("", "size=1", "{\"text\":\"a\"}", 200)]
    public async Task The_body_stays_after_permission(string refused, string sent, string body, int status)
    {
        var rest = await Rest("notes", sent, refused, body: body);

        Assert.Equal(status, rest.Status);
    }

    private static Dictionary<string, StringValues> Values(string sent) =>
        sent.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .GroupBy(x => x[0], x => x[1], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => new StringValues([.. x]), StringComparer.OrdinalIgnoreCase);

    private static (OperationScript, DefaultHttpContext) Context(string refused, string? user)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        verdicts.Refused.UnionWith(refused.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Type Host(string name) => Built.Value.GetType("Shop." + name, true)!;
        var context = OperationCallFixture.Context(script, user, services => services
            .AddSingleton(verdicts)
            .AddSingleton(Host("Access"))
            .AddSingleton(typeof(IAuthorizer), Host("Authorizer")));
        return (script, context);
    }

    private static async Task<(int Status, string Error, IReadOnlyList<string> Log)> Rest(
        string route, string sent, string refused, string? user = ArgumentRun.User, string? body = null)
    {
        var (script, context) = Context(refused, user);
        var values = Values(sent);
        if (values.Remove("tenantId", out var tenant)) context.Request.RouteValues["tenantId"] = tenant.ToString();
        context.Request.Query = new QueryCollection(values);
        if (body is not null)
        {
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        }

        var answer = await OperationCallFixture.Rest(Built.Value, "/api/v1/asked/" + route, context);
        return (answer.StatusCode, Error(answer), script.Log);
    }

    private static string Error(EndpointRuntimeHarness.Captured answer)
    {
        if (answer.StatusCode != 400) return "";
        using var document = JsonDocument.Parse(answer.Body);
        return document.RootElement.GetProperty("error").GetString()!;
    }

    private static async Task<(CallResult Result, IReadOnlyList<string> Log)> Call(
        string action, string sent, string refused, string? user = ArgumentRun.User)
    {
        var (script, context) = Context(refused, user);
        var method = OperationCallFixture.Find(Built.Value, "Asked_" + action);
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(Values(sent), null), CancellationToken.None])!;

        return (result, script.Log);
    }
}
