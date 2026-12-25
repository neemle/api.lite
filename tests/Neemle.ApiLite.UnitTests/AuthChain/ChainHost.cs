using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

internal sealed class ChainReply(HttpContext context)
{
    internal HttpContext Context { get; } = context;

    internal int Status => Context.Response.StatusCode;

    internal string Body => Encoding.UTF8.GetString(((MemoryStream)Context.Response.Body).ToArray());

    internal string? Challenge => Context.Response.Headers.WWWAuthenticate.Count == 0 ? null : Context.Response.Headers.WWWAuthenticate.ToString();
}

// A started host for the provider chain: a REST module whose actions do what the generated code does (ask the
// IAuthenticator, answer Unauthorized() when it says no one, then run), and an MCP host on a configurable path, both
// mapped through the real MapApiLite and called through the endpoints it produced.
internal sealed class ChainHost
{
    internal const string ProtectedPath = "/api/v1/chain/protected";
    internal const string OpenPath = "/api/v1/chain/open";
    internal const string BodyPath = "/api/v1/chain/body";
    internal const string McpLookalikePath = "/mcp/things";
    internal const string Subject = "user-1";

    internal ChainHost()
    {
    }

    internal int Ran { get; private set; }

    internal string? RanAs { get; private set; }

    internal int OpenRan { get; private set; }

    internal ServiceProvider Services { get; private set; } = null!;

    internal Routes Routes { get; private set; } = null!;

    internal static AuthPrincipal Principal(string subject = Subject) => new(subject, "fake", CredentialKind.Bearer);

    internal static AuthChallenge Bearer(string? error = null) => new("Bearer") { Realm = "chain", Error = error };

    // The options configure the providers and the time bound; the time provider, a host authenticator and the
    // surfaces are the rest of what a host chooses.
    internal static ChainHost Start(
        Action<ApiLiteOptions> options, TimeProvider? time = null, IAuthenticator? host = null, bool hostFirst = false,
        bool rest = true, bool mcp = true, bool protectedMcp = true, Action<IServiceCollection>? configureServices = null,
        ApiLiteMcpHostRegistration? mcpHost = null)
    {
        var chain = new ChainHost();
        Isolated(() =>
        {
            if (rest)
            {
                ApiLiteRegistry.Register(chain.Module());
                ApiLiteRegistry.Register(Second());
            }

            if (mcp)
                ApiLiteRegistry.RegisterMcpHost(mcpHost ?? new ApiLiteMcpHostRegistration(
                    "ChainAsm", "ChainHost", _ => new EmptyHost(),
                    protectedMcp ? [new ApiLiteRequirement(typeof(IAuthenticator), "Chain.Tool")] : []));
            var services = new ServiceCollection().AddLogging().AddRouting();
            if (time is not null) services.AddSingleton(time);
            if (host is not null && hostFirst) services.AddSingleton(host);
            services.AddApiLite(options);
            if (host is not null && !hostFirst) services.AddSingleton(host);
            configureServices?.Invoke(services);
            chain.Services = services.BuildServiceProvider();
            chain.Routes = new Routes(chain.Services);
            chain.Routes.MapApiLite();
        });
        return chain;
    }

    internal RouteEndpoint[] Endpoints() =>
        [.. Routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];

    internal RouteEndpoint Endpoint(string raw) => Endpoints().Single(e => e.RoutePattern.RawText == raw);

    // The request starts on a pool thread and runs until it first waits; what comes back is the task it left in flight. A
    // step that blocked on its provider would never hand that task back, and the test awaiting it would hang under its
    // per-test timeout instead of blocking the test thread, where no timeout reaches.
    internal async Task<(Task Request, HttpContext Context)> Begin(
        string raw, string method = "GET", string? contentType = null, string body = "", Action<HttpContext>? prepare = null)
    {
        var context = new DefaultHttpContext { RequestServices = Services };
        context.Request.Method = method;
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Response.Body = new MemoryStream();
        prepare?.Invoke(context);
        var endpoint = Endpoint(raw);
        var handed = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() =>
        {
            try { handed.SetResult(endpoint.RequestDelegate!(context)); }
            catch (Exception e) { handed.SetException(e); }
        });
        return (await handed.Task, context);
    }

    internal async Task<ChainReply> Send(
        string raw, string method = "GET", string? contentType = null, string body = "", Action<HttpContext>? prepare = null)
    {
        var (request, context) = await Begin(raw, method, contentType, body, prepare);
        await request;
        return new ChainReply(context);
    }

    internal Task<ChainReply> Rpc(string method = "ping", string contentType = "application/json", string path = "/mcp") =>
        Send(path, "POST", contentType, "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"}");

    // A second module, so that the enumeration covers more than one and a verb other than GET.
    internal const string SecondPutPath = "/api/v1/second/put";
    internal const string SecondDeletePath = "/api/v1/second/delete";

    private static ApiLiteModule Second() => new(
        "ChainAsm2",
        app =>
        {
            app.MapPut(SecondPutPath, (HttpContext ctx) => Results.Text("put").ExecuteAsync(ctx));
            app.MapDelete(SecondDeletePath, (HttpContext ctx) => Results.Text("delete").ExecuteAsync(ctx));
        },
        "\"/q\":{}", "\"T\":{}");

    internal Task ProtectedAction(HttpContext ctx) => Guarded(ctx);

    private ApiLiteModule Module() => new(
        "ChainAsm",
        app =>
        {
            app.MapGet(ProtectedPath, Guarded);
            app.MapGet(McpLookalikePath, Guarded);
            app.MapPost(BodyPath, GuardedBody);
            app.MapGet(OpenPath, Open);
        },
        "\"/p\":{}", "\"S\":{}", [new ApiLiteRequirement(typeof(IAuthenticator), "ChainController.Protected")]);

    // What EndpointEmit writes for an [Authorize] action, and only that.
    private async Task Guarded(HttpContext ctx)
    {
        if (!await Authenticated(ctx)) return;
        await Run(ctx);
    }

    private async Task GuardedBody(HttpContext ctx)
    {
        if (!await Authenticated(ctx)) return;
        if (!ctx.Request.HasJsonContentType())
        {
            await ApiHelpers.Error(StatusCodes.Status415UnsupportedMediaType, "request body must be JSON").ExecuteAsync(ctx);
            return;
        }

        await Run(ctx);
    }

    private async Task<bool> Authenticated(HttpContext ctx)
    {
        RanAs = ctx.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(ctx);
        if (RanAs is not null) return true;
        await ApiHelpers.Unauthorized().ExecuteAsync(ctx);
        return false;
    }

    private async Task Run(HttpContext ctx)
    {
        Ran++;
        await Results.Text("ran:" + RanAs, "text/plain").ExecuteAsync(ctx);
    }

    private Task Open(HttpContext ctx)
    {
        OpenRan++;
        return Results.Text("open", "text/plain").ExecuteAsync(ctx);
    }

    private sealed class EmptyHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [];
    }
}
