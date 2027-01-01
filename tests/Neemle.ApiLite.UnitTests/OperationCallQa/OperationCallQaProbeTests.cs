using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallQaProbeTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Enter = "global::Neemle.ApiLite.Tests.OperationScript.Enter";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "free.use")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access),
            Reach = nameof(Shop.Access.ReachTenant), Permission = nameof(Shop.Access.Permitted))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(Shop.Access),
            Reach = nameof(Shop.Access.ReachOrg), Permission = nameof(Shop.Access.OrgPermitted))]
        [assembly: ApiLiteGate(typeof(Shop.ScopeAttribute), Model = "tenantId", Method = nameof(Shop.Access.Scoped))]
        [assembly: ApiLiteFacts(typeof(Shop.Facts))]
        [assembly: ApiLiteDenialAudit(typeof(Shop.Trail), nameof(Shop.Trail.Record))]

        namespace Shop
        {
            public sealed class ScopeAttribute(string value) : Attribute
            {
                public string Value => value;
            }

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> ReachTenant(Guid caller, Guid id) => Ask("reach " + caller + " " + id, "reach");
                public Task<bool> ReachOrg(Guid caller, string id) => Ask("reach " + caller + " " + id, "reach");
                public Task<bool> Scoped(Guid caller, Guid id, string argument) =>
                    Ask("scoped " + argument + " " + id, "scoped");
                public Task<bool> Permitted(Guid caller, Guid id, string permission) =>
                    Ask("permission " + permission + " " + caller + " " + id, "permission");
                public Task<bool> OrgPermitted(Guid caller, string id, string permission) =>
                    Ask("permission " + permission + " " + caller + " " + id, "permission");

                private Task<bool> Ask(string asked, string question)
                {
                    script.Log.Add(asked);
                    return Task.FromResult(verdicts.Grants(question));
                }
            }

            public sealed class Authorizer(OperationScript script, GateVerdicts verdicts) : IAuthorizer
            {
                public Task<bool> HasPermissionAsync(string userId, string permission)
                {
                    script.Log.Add("authorizer " + userId + " " + permission);
                    return Task.FromResult(verdicts.Grants("authorizer"));
                }
            }

            public sealed class Stage(OperationScript script, GateVerdicts verdicts) : IAdmissionStage
            {
                public ValueTask<bool> AdmitAsync(HttpContext ctx)
                {
                    var facts = Facts.Of(ctx);
                    script.Log.Add("routes " + ctx.Request.RouteValues.Count);
                    script.Log.Add("stage " + facts.TenantId + " " + facts.OrgId);
                    return ValueTask.FromResult(verdicts.Grants("stage"));
                }
            }

            public sealed class Trail(OperationScript script)
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId)
                {
                    script.Log.Add("audit " + actor + " " + entityType + " " + entityId + " " + attempted + " "
                        + tenantId);
                    return Task.CompletedTask;
                }
            }

            public sealed class Facts
            {
                private static readonly object Key = new();

                public Guid? TenantId { get; set; }
                public string? OrgId { get; set; }

                public static Facts Of(HttpContext ctx)
                {
                    if (ctx.Items.TryGetValue(Key, out var stored) && stored is Facts facts) return facts;
                    var fresh = new Facts();
                    ctx.Items[Key] = fresh;
                    return fresh;
                }
            }

            [Authorize]
            [ApiController("qa")]
            public sealed partial class QaController
            {
                private static Task<Outcome<int>> Ran() => OperationScript.Current.Answer(1);

                [Grpc] [Scope("admin")] [Get("t/{tenantId}/scoped")] public Task<Outcome<int>> Scoped() => Ran();

                [Grpc] [Get("t/{tenantId}/two")] [Put("t/{tenantId}/twice")]
                public Task<Outcome<int>> Twice() => Ran();

                [Grpc] [RequirePermission("x.write")] [AuditPermissionDenial("org", "write")] [Get("o/{orgId}/w")]
                public Task<Outcome<int>> Org() => Ran();

                [Grpc] [RequirePermission("x.write")] [AuditPermissionDenial("tenant", "write")]
                [Get("t/{TenantId}/cased")]
                public Task<Outcome<int>> Cased() => Ran();

                [Grpc] public partial Task<Outcome<int>> Split();

                [RequirePermission("free.use")] [Get("split")]
                public partial Task<Outcome<int>> Split() => Ran();

                [Grpc] [Get("over/a")] public Task<Outcome<int>> Over() => Ran();

                [Soap] [RequirePermission("free.use")] [Get("over/b")]
                public Task<Outcome<int>> Over(CancellationToken token) => Ran();
            }

            [Authorize]
            [ApiController("t/{tenantId}/sub")]
            public sealed class SubController
            {
                [Grpc] [Get("x")] public Task<Outcome<int>> Deep() => OperationScript.Current.Answer(1);
            }

            [ApiController("bare")]
            public sealed class BareController
            {
                [Grpc] [RequirePermission("free.use")] [Get("need")]
                public Task<Outcome<int>> Need() => OperationScript.Current.Answer(1);
            }
        }
        """;

    private static readonly Case[] Cases =
    [
        new("Scoped", "__c.Scoped(", "/qa/t/{tenantId}/scoped", "tenantId"),
        new("Twice", "__c.Twice(", "/qa/t/{tenantId}/two", "tenantId"),
        new("Org", "__c.Org(", "/qa/o/{orgId}/w", "orgId"),
        new("Cased", "__c.Cased(", "/qa/t/{TenantId}/cased", "tenantId"),
        new("Split", "__c.Split(", "/qa/split", null),
        new("OverPlain", "__c.Over()", "/qa/over/a", null),
        new("OverToken", "__c.Over(ct)", "/qa/over/b", null),
        new("Deep", "__c.Deep(", "/t/{tenantId}/sub/x", "tenantId"),
        new("Need", "__c.Need(", "/bare/need", null),
    ];

    private static readonly string[] Refusals =
    [
        "", "reach", "scoped", "permission", "stage", "authorizer", "permission,stage", "reach,permission",
    ];

    [Theory(DisplayName = "[APIL-238 QA] every case, caller and verdict asks and answers on a call as on REST")]
    [InlineData(Enter)]
    [InlineData("none")]
    public async Task A_call_matches_the_endpoint_everywhere(string actor)
    {
        var built = Build(actor);
        var mismatches = new List<string>();
        foreach (var one in Cases)
        foreach (var refuse in Refusals)
        foreach (var user in new[] { User, null, "alice" })
        {
            var rest = await Rest(built, one, user, refuse);
            var call = await Call(built, one, user, refuse);
            var expected = Line(rest);
            var seen = Line(call);
            if (expected != seen)
                mismatches.Add(one.Name + " [" + refuse + "] " + user + ": REST " + expected + " | CALL " + seen);
        }

        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches));
    }

    [Theory(DisplayName = "[APIL-238 QA] the allowed and refused shapes are the declared ones")]
    [InlineData("Scoped", "", CallStatus.Ok, "scoped admin")]
    [InlineData("Scoped", "scoped", CallStatus.Forbidden, "scoped admin")]
    [InlineData("Twice", "reach", CallStatus.Forbidden, "reach ")]
    [InlineData("Org", "permission", CallStatus.Forbidden, "audit " + User + " org")]
    [InlineData("Cased", "permission", CallStatus.Forbidden, "audit " + User + " tenant")]
    [InlineData("Split", "authorizer", CallStatus.Forbidden, "authorizer " + User + " free.use")]
    [InlineData("OverPlain", "authorizer", CallStatus.Ok, "action")]
    [InlineData("OverToken", "authorizer", CallStatus.Forbidden, "authorizer " + User + " free.use")]
    [InlineData("Deep", "reach", CallStatus.Forbidden, "reach ")]
    [InlineData("Need", "authorizer", CallStatus.Forbidden, "authorizer " + User + " free.use")]
    public async Task The_shape_is_the_declared_one(string name, string refuse, CallStatus status, string logged)
    {
        var call = await Call(Build(Enter), Cases.Single(x => x.Name == name), User, refuse);

        Assert.Equal(status, call.Status);
        Assert.Contains(call.Log, x => x.StartsWith(logged, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-238 QA] an admission stage reads route values on REST and none on a call")]
    public async Task A_stage_reads_no_route_values_on_a_call()
    {
        var built = Build(Enter);
        var one = Cases.Single(x => x.Name == "Twice");

        var rest = await Rest(built, one, User, "");
        var call = await Call(built, one, User, "");

        Assert.Contains("routes 1", rest.Log);
        Assert.Contains("routes 0", call.Log);
    }

    private static string Line(Seen seen) =>
        seen.Status + " " + seen.Text + " :: "
        + string.Join(" ; ", seen.Log.Where(x => !x.StartsWith("routes ", StringComparison.Ordinal)));

    private static Built Build(string actor)
    {
        var run = OperationCallFixture.Generate(
            Source, OperationCallFixture.Properties(actor, "none"),
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var texts = run.Result.Results.SelectMany(x => x.GeneratedSources)
            .Where(x => x.HintName.StartsWith(OperationCallFixture.Prefix, StringComparison.Ordinal))
            .ToDictionary(
                x => x.HintName[OperationCallFixture.Prefix.Length..^".g.cs".Length], x => x.SourceText.ToString());
        return new Built(GeneratedFixture.Load(run), texts);
    }

    private static (OperationScript, DefaultHttpContext) Context(Assembly assembly, string? user, string refuse)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        verdicts.Refused.UnionWith(refuse.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Type Host(string name) => assembly.GetType("Shop." + name, true)!;
        var context = OperationCallFixture.Context(script, user, services => services
            .AddSingleton(verdicts)
            .AddSingleton(Host("Access"))
            .AddSingleton(Host("Trail"))
            .AddSingleton(typeof(IAuthorizer), Host("Authorizer"))
            .AddSingleton(typeof(IAdmissionStage), Host("Stage")));
        return (script, context);
    }

    private static string Id(string token) =>
        token == "orgId" ? "acme" : "22222222-2222-2222-2222-222222222222";

    private static async Task<Seen> Call(Built built, Case one, string? user, string refuse)
    {
        var (script, context) = Context(built.Assembly, user, refuse);
        var name = built.Texts.Single(x => x.Value.Contains(one.Invocation, StringComparison.Ordinal)).Key;
        var method = built.Assembly.GetType("Neemle.ApiLite.Generated." + name, true)!
            .GetMethod("CallAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        var values = new Dictionary<string, StringValues>();
        if (one.Token is { } token) values[token] = Id(token);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;

        return new Seen(result.Status, result.Text, script.Log);
    }

    private static async Task<Seen> Rest(Built built, Case one, string? user, string refuse)
    {
        var (script, context) = Context(built.Assembly, user, refuse);
        if (one.Token is { } token) context.Request.RouteValues[token] = Id(token);
        var endpoint = EndpointRuntimeHarness.Endpoints(built.Assembly, context.RequestServices).Single(e =>
            e.RoutePattern.RawText!.EndsWith(one.Route, StringComparison.Ordinal));
        var body = new MemoryStream();
        context.Response.Body = body;
        await endpoint.RequestDelegate!(context);

        var status = context.Response.StatusCode switch
        {
            200 => CallStatus.Ok,
            400 => CallStatus.BadRequest,
            401 => CallStatus.Unauthenticated,
            403 => CallStatus.Forbidden,
            var other => throw new InvalidOperationException("no status of a call: " + other),
        };
        if (status == CallStatus.Ok) return new Seen(status, null, script.Log);
        using var document = JsonDocument.Parse(body.ToArray());
        return new Seen(status, document.RootElement.GetProperty("error").GetString(), script.Log);
    }

    private sealed record Case(string Name, string Invocation, string Route, string? Token);

    private sealed record Built(Assembly Assembly, Dictionary<string, string> Texts);

    private sealed record Seen(CallStatus Status, string? Text, List<string> Log);
}
