using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class ArgumentRun
{
    internal const string User = "11111111-1111-1111-1111-111111111111";

    internal static readonly Lazy<Assembly> Built = new(() => GeneratedFixture.Load(Generated()));

    internal static GeneratorCompileHarness.Outcome Generated()
    {
        var run = OperationCallFixture.Generate(
            ArgumentHost.Source, BuildProperties.None,
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run;
    }

    internal static async Task<ArgumentSeen> Call(ArgumentRequest request, CancellationToken token = default)
    {
        var (script, context) = Context(request);
        var call = OperationCallFixture.Find(Built.Value, request.Action);
        Assert.NotNull(call);
        var body = new MemoryStream();
        context.Response.Body = body;
        var sent = new OperationRequest(request.Grouped(StringComparer.Ordinal), null);

        var result = await (Task<CallResult>)call.Invoke(null, [context, sent, token])!;

        Assert.Equal(0, body.Length);
        return new ArgumentSeen(result.Status, result.Text, script.Log) { Token = script.Token };
    }

    internal static async Task<ArgumentSeen> Rest(ArgumentRequest request)
    {
        var (script, context) = Context(request);
        var tokens = RouteTokenReader.Names(request.Route).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var query = request.Grouped(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in query.Where(x => tokens.Contains(x.Key)).ToList())
        {
            context.Request.RouteValues[name] = value.ToString();
            query.Remove(name);
        }

        context.Request.Query = new QueryCollection(query);
        var answer = await OperationCallFixture.Rest(Built.Value, request.Route, context);
        var status = Status(answer.StatusCode);
        return new ArgumentSeen(status, status == CallStatus.Ok ? null : Text(answer), script.Log);
    }

    private static CallStatus Status(int code) => code switch
    {
        200 => CallStatus.Ok,
        400 => CallStatus.BadRequest,
        401 => CallStatus.Unauthenticated,
        403 => CallStatus.Forbidden,
        _ => throw new InvalidOperationException("no status of a call: " + code),
    };

    private static string? Text(EndpointRuntimeHarness.Captured answer)
    {
        using var document = JsonDocument.Parse(answer.Body);
        return document.RootElement.GetProperty("error").GetString();
    }

    private static (OperationScript, DefaultHttpContext) Context(ArgumentRequest request)
    {
        var script = new OperationScript();
        var verdicts = new GateVerdicts();
        verdicts.Refused.UnionWith(request.Refuse.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Type Host(string name) => Built.Value.GetType("Shop." + name, true)!;
        var context = OperationCallFixture.Context(script, request.User, services => services
            .AddSingleton(verdicts)
            .AddSingleton(Host("Access"))
            .AddSingleton(Host("Trail"))
            .AddSingleton(typeof(IAuthorizer), Host("Authorizer")));
        return (script, context);
    }
}
