using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite.Tests;

// Sends one request through the endpoint a generated assembly maps for a route and verb, the way the host would, and
// returns what the [SEC] suites judge: the status, the body text and the request facts the gates deposited.
internal static class SecEndpoints
{
    internal sealed record Response(int Status, string Text, RequestFacts Facts);

    internal static async Task<Response> SendAsync(
        Assembly generated, IServiceProvider services, string verb, string route,
        IReadOnlyDictionary<string, string>? routeValues = null, Action<HttpContext>? prepare = null)
    {
        var endpoint = EndpointRuntimeHarness.Endpoints(generated, services)
            .Single(e => e.RoutePattern.RawText == route
                && e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(verb));
        HttpContext? seen = null;
        var captured = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, routeValues ?? new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = verb;
                prepare?.Invoke(ctx);
                seen = ctx;
            });
        return new Response(captured.StatusCode, captured.Text, RequestFacts.Of(seen!));
    }
}
