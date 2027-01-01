using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class OperationCallGateRun
{
    internal const string User = "11111111-1111-1111-1111-111111111111";

    internal const string Note = "33333333-3333-3333-3333-333333333333";

    internal const string Enter = "global::Neemle.ApiLite.Tests.OperationScript.Enter";

    private static readonly Lazy<Assembly> Entered = new(() => Build(Enter));

    private static readonly Lazy<Assembly> Unentered = new(() => Build("none"));

    internal static Dictionary<string, string> Ids(string action) => action switch
    {
        "Reached" or "Owned" or "Read" => new() { ["tenantId"] = GateVerdicts.Tenant.ToString() },
        "Written" or "Note" => new() { ["noteId"] = Note },
        "Org" => new() { ["orgId"] = "acme" },
        "Job" => new() { ["jobId"] = "7" },
        "Run" => new() { ["runId"] = "9000000000" },
        "Skipped" => new() { ["tenantId"] = "not read" },
        _ => new(),
    };

    internal static async Task<Seen> Call(Request request)
    {
        var assembly = request.Actor ? Entered.Value : Unentered.Value;
        var (script, context) = Context(assembly, request);
        var values = request.Values.ToDictionary(x => x.Key, x => new StringValues(x.Value));
        var call = OperationCallFixture.Find(assembly, request.Controller + "_" + request.Action);
        Assert.NotNull(call);
        var body = new MemoryStream();
        context.Response.Body = body;

        var result = await (Task<CallResult>)call.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;

        Assert.Equal(0, body.Length);
        Assert.Equal(result.Status == CallStatus.Ok, result.Value is not null);
        return new Seen(result.Status, result.Text, script.Log);
    }

    internal static async Task<Seen> Rest(Request request)
    {
        var assembly = request.Actor ? Entered.Value : Unentered.Value;
        var (script, context) = Context(assembly, request);
        foreach (var (name, value) in request.Values) context.Request.RouteValues[name] = value;

        var answer = await OperationCallFixture.Rest(assembly, Route(request), context);

        var status = answer.StatusCode switch
        {
            200 => CallStatus.Ok,
            400 => CallStatus.BadRequest,
            401 => CallStatus.Unauthenticated,
            403 => CallStatus.Forbidden,
            429 => CallStatus.StageAnswered,
            var other => throw new InvalidOperationException("no status of a call: " + other),
        };
        return new Seen(status, Text(status, answer), script.Log);
    }

    private static string? Text(CallStatus status, EndpointRuntimeHarness.Captured answer)
    {
        if (status is CallStatus.Ok or CallStatus.StageAnswered) return null;
        using var document = JsonDocument.Parse(answer.Body);
        return document.RootElement.GetProperty("error").GetString();
    }

    private static string Route(Request request) => "/api/v1/" + request.Action switch
    {
        "Reached" => "gated/t/{tenantId}",
        "Owned" => "gated/t/{tenantId}/owned",
        "Written" => "gated/n/{noteId}",
        "Read" => "gated/t/{tenantId}/read",
        "Org" => "gated/o/{orgId}",
        "Job" => "gated/j/{jobId}",
        "Run" => "gated/r/{runId}",
        "Free" => "gated/free",
        "Plain" => "gated/plain",
        "Skipped" => "skipping/t/{tenantId}",
        "Note" => "masked/n/{noteId}",
        _ => "open/any",
    };

    private static (OperationScript, DefaultHttpContext) Context(Assembly assembly, Request request)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts { StageStatus = request.StageStatus };
        verdicts.Refused.UnionWith(request.Refuse.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Type Host(string name) => assembly.GetType("Shop." + name, true)!;
        var context = OperationCallFixture.Context(script, request.User, services => services
            .AddSingleton(verdicts)
            .AddSingleton(Host("Access"))
            .AddSingleton(Host("Trail"))
            .AddSingleton(typeof(IAuthorizer), Host("Authorizer"))
            .AddSingleton(typeof(IAdmissionStage), Host("Stage")));
        return (script, context);
    }

    private static Assembly Build(string actor)
    {
        var run = OperationCallFixture.Generate(
            OperationCallGateHost.Source, OperationCallFixture.Properties(actor, "none"),
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    }

    internal static Request Of(string action) => new(Controller(action), action, Ids(action));

    private static string Controller(string action) => action switch
    {
        "Skipped" => "SkippingController",
        "Any" => "OpenController",
        "Note" => "MaskedController",
        _ => "GatedController",
    };

    internal sealed record Request(string Controller, string Action, Dictionary<string, string> Values)
    {
        public string Refuse { get; init; } = "";

        public int StageStatus { get; init; }

        public string? User { get; init; } = OperationCallGateRun.User;

        public bool Actor { get; init; } = true;
    }

    internal sealed record Seen(CallStatus Status, string? Text, List<string> Log);
}
