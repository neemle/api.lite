using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite.Tests;

// Sends one request through the endpoint a generated assembly maps for a route and verb, the way the host would, and
// returns what the [SEC] suites judge: the status, the body text, the request facts the gates deposited and how many
// times an action ran (the fixture's Marker.Calls counter, reset before the request; -1 when it has none).
internal static class SecEndpoints
{
    internal sealed record Response(int Status, string Text, RequestFacts Facts, int Ran);

    // What a request adds to its verb and route: the route values, a step that prepares the HttpContext, and the
    // endpoints already mapped (a test that keeps the application alive maps once and sends many).
    internal sealed record Input(
        IReadOnlyDictionary<string, string>? RouteValues = null, Action<HttpContext>? Prepare = null,
        IReadOnlyList<RouteEndpoint>? Endpoints = null);

    internal static IReadOnlyList<RouteEndpoint> Map(Assembly generated, IServiceProvider services) =>
        [.. EndpointRuntimeHarness.Endpoints(generated, services)];

    internal static Task<Response> SendAsync(
        Assembly generated, IServiceProvider services, string verb, string route,
        IReadOnlyDictionary<string, string> routeValues) =>
        SendAsync(generated, services, verb, route, new Input(routeValues));

    internal static Task<Response> SendAsync(
        Assembly generated, IServiceProvider services, string verb, string route, Action<HttpContext> prepare) =>
        SendAsync(generated, services, verb, route, new Input(Prepare: prepare));

    internal static async Task<Response> SendAsync(
        Assembly generated, IServiceProvider services, string verb, string route, Input? input = null)
    {
        SecProbe.Reset(generated);
        var endpoint = (input?.Endpoints ?? Map(generated, services))
            .Single(e => e.RoutePattern.RawText == route
                && e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(verb));
        HttpContext? seen = null;
        var captured = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, input?.RouteValues ?? new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = verb;
                input?.Prepare?.Invoke(ctx);
                seen = ctx;
            });
        return new Response(captured.StatusCode, captured.Text, RequestFacts.Of(seen!), SecProbe.Calls(generated));
    }
}
