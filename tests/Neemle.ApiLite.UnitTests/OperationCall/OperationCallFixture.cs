using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-237: builds a fixture with the generators a marked web application runs, and calls its operation calls.
internal static class OperationCallFixture
{
    internal const string Prefix = "ApiLite.Operation.";

    // Markers.cs and Shop.cs as one assembly that references the platform, the runtime and this test assembly.
    internal static GeneratorCompileHarness.Outcome Generate(
        string source, BuildProperties properties, params IIncrementalGenerator[] generators)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var compilation = GeneratorCompileHarness.Compile(
            "OperationCalls" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(ProtocolFixture.Markers, path: "Markers.cs"),
                GeneratorCompileHarness.Parse(source, path: "Shop.cs")],
            references);
        return GeneratorCompileHarness.Run(compilation, properties, generators);
    }

    // A fresh set of the generators of a marked web application, MCP included.
    internal static IIncrementalGenerator[] Application() =>
    [
        new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator(), new OpenApiGenerator(),
        new McpToolGenerator(), new RegistrationGenerator(),
    ];

    internal static Assembly Load(string source, BuildProperties? properties = null)
    {
        var run = Generate(source, properties ?? BuildProperties.None, Application());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    }

    internal static BuildProperties Properties(string actor, string uniqueCatch) =>
        new(new Dictionary<string, string>
        {
            ["build_property.ApiLiteActorEnter"] = actor,
            ["build_property.ApiLiteUniqueViolationCatch"] = uniqueCatch,
        });

    // The names of the operation call files of a run, without their common start and end.
    internal static string[] Files(GeneratorCompileHarness.Outcome run) =>
    [
        .. run.Result.Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.HintName)
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(name => name[Prefix.Length..^".g.cs".Length])
            .Order(StringComparer.Ordinal),
    ];

    // The operation call of one action, named as "Controller_Action"; none where no call was written for it.
    internal static MethodInfo? Find(Assembly assembly, string action) =>
        assembly.GetTypes()
            .SingleOrDefault(t => t.Namespace == "Neemle.ApiLite.Generated"
                && t.Name.StartsWith(action + "_", StringComparison.Ordinal)
                && t.Name.EndsWith("Call", StringComparison.Ordinal))
            ?.GetMethod("CallAsync", BindingFlags.NonPublic | BindingFlags.Static);

    // A call with a request that carries nothing.
    internal static Task<CallResult> Call(
        Assembly assembly, string action, HttpContext context, CancellationToken token = default)
    {
        var request = new OperationRequest(new Dictionary<string, StringValues>(), null);
        var call = Find(assembly, action);
        Xunit.Assert.NotNull(call);
        return (Task<CallResult>)call.Invoke(null, [context, request, token])!;
    }

    // A request of the caller, whose script is the current one from here on.
    internal static DefaultHttpContext Context(
        OperationScript script, string? user, Action<IServiceCollection>? more = null)
    {
        OperationScript.Current = script;
        var services = EndpointRuntimeHarness.BaseServices(user);
        services.AddSingleton(script);
        more?.Invoke(services);
        return new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
    }

    // What the REST endpoint of a route answers the same caller and script.
    internal static async Task<EndpointRuntimeHarness.Captured> Rest(
        Assembly assembly, string route, HttpContext context)
    {
        var endpoint = EndpointRuntimeHarness.Endpoints(assembly, context.RequestServices)
            .Single(e => e.RoutePattern.RawText == route);
        var body = new MemoryStream();
        context.Response.Body = body;
        await endpoint.RequestDelegate!(context);
        return new EndpointRuntimeHarness.Captured(
            context.Response.StatusCode, body.ToArray(), context.Response.ContentType);
    }
}
