using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// A host with one REST action per scheme list, written as the generator writes an [Authorize] action, mapped through
// the real MapApiLite, and the caller check of a protocol surface built from the same options.
internal sealed class ProtocolAuthHost
{
    private readonly ServiceProvider services;
    private readonly Routes routes;

    private ProtocolAuthHost(ServiceProvider services)
    {
        this.services = services;
        routes = new Routes(services);
    }

    // Null is an action that names no scheme.
    internal static IReadOnlyList<string?> Lists { get; } = [null, "a", "b", "a,b"];

    internal static ProtocolAuthHost Start(
        Action<ApiLiteOptions> configure, IAuthenticator? authenticator = null, TimeProvider? time = null)
    {
        ProtocolAuthHost? host = null;
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module());
            var collection = new ServiceCollection().AddLogging().AddRouting();
            if (time is not null) collection.AddSingleton(time);
            if (authenticator is not null) collection.AddSingleton(authenticator);
            collection.AddApiLite(configure);
            host = new ProtocolAuthHost(collection.BuildServiceProvider());
            host.routes.MapApiLite();
        });
        return host!;
    }

    internal ProtocolAuthentication On(AuthSurface surface) =>
        new(surface, services.GetRequiredService<ApiLiteOptions>().Auth);

    internal DefaultHttpContext Context(Action<HttpContext>? prepare = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "GET";
        context.Response.Body = new MemoryStream();
        prepare?.Invoke(context);
        return context;
    }

    // The REST action of this list, asked with the context it is given.
    internal Task RestAsync(string? list, HttpContext context)
    {
        var endpoint = routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == Path(list));
        context.SetEndpoint(endpoint);
        return endpoint.RequestDelegate!(context);
    }

    internal static string Body(HttpContext context) =>
        Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    private static string Path(string? list) => "/api/v1/protocol-auth/" + (list?.Replace(',', '-') ?? "any");

    private static ApiLiteModule Module() => new(
        "ProtocolAuth",
        app =>
        {
            foreach (var list in Lists)
            {
                var mapped = app.MapGet(Path(list), Guarded);
                if (list is not null) mapped.WithMetadata(new AuthorizeAttribute { Scheme = list });
            }
        },
        "\"/pa\":{}", "\"PA\":{}", [new ApiLiteRequirement(typeof(IAuthenticator), "ProtocolAuth.Action")]);

    private static async Task Guarded(HttpContext context)
    {
        if (await GuardedAction.Authenticate(context) is { } user)
        {
            await context.Response.WriteAsync("ran:" + user);
        }
    }
}
