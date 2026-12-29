using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed class PatLiveHost : IAsyncDisposable
{
    internal const string ProtectedPath = "/api/v1/live/protected";
    internal const string Token = "pat-live-token-1";
    internal const string Subject = "pat-live-user";
    internal const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}";
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly object gate = new();
    private readonly PatLogCapture logs = new(scopes: false);
    private readonly List<string> tokens = [];
    private LoopbackMcpHost host = null!;

    private PatLiveHost()
    {
    }

    internal ManualTimeProvider Time { get; } = new();

    internal HttpClient Client { get; private set; } = null!;

    internal FakeAuthenticationProvider RestFirst { get; } = new("rest-first");

    internal FakeAuthenticationProvider McpSecond { get; } = new("mcp-second");

    internal int Lookups
    {
        get
        {
            lock (gate)
            {
                return tokens.Count;
            }
        }
    }

    internal string Logs => logs.All;

    internal static async Task<PatLiveHost> StartAsync(
        Func<string, CancellationToken, ValueTask<PatIdentity?>>? lookup = null, PatOptions? options = null)
    {
        var live = new PatLiveHost();
        var pat = new PatAuthenticationProvider(live.Counting(lookup ?? Known), options);
        live.host = await LoopbackMcpHost.StartAsync(
            services => live.Configure(services, pat),
            app => MapIsolated(app, ProtectedModule()));
        live.Client = live.host.Client();
        return live;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await host.DisposeAsync();
    }

    private static ValueTask<PatIdentity?> Known(string token, CancellationToken cancellationToken) =>
        ValueTask.FromResult<PatIdentity?>(token == Token ? new PatIdentity(Subject, "live-id-1") : null);

    private static ApiLiteModule ProtectedModule() => new(
        "PatLive",
        app => app.MapGet(ProtectedPath, async (HttpContext ctx) =>
        {
            if (await GuardedAction.Authenticate(ctx) is { } user) await Results.Text("ran:" + user).ExecuteAsync(ctx);
        }),
        "\"/p\":{}",
        "\"S\":{}",
        [new ApiLiteRequirement(typeof(IAuthenticator), "Live.Protected")]);

    private static void MapIsolated(WebApplication app, ApiLiteModule module) => RegistryAlone.Run(
        (modules, hosts) =>
        {
            modules.Add(module);
            hosts.Add(new ApiLiteMcpHostRegistration(
                "PatLive", nameof(EmptyHost), _ => new EmptyHost(),
                [new ApiLiteRequirement(typeof(IAuthenticator), "Live.Tool")]));
            return app.MapApiLite();
        });

    private Func<string, CancellationToken, ValueTask<PatIdentity?>> Counting(
        Func<string, CancellationToken, ValueTask<PatIdentity?>> inner) => (token, cancellationToken) =>
    {
        lock (gate)
        {
            tokens.Add(token);
        }

        return inner(token, cancellationToken);
    };

    private void Configure(IServiceCollection services, PatAuthenticationProvider pat)
    {
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton<ILoggerProvider>(logs);
        services.AddApiLite(options =>
        {
            options.Auth.ProviderTimeout = Bound;
            options.Auth.Rest.Use(RestFirst);
            options.Auth.Rest.Use(pat);
            options.Auth.Mcp.Use(pat);
            options.Auth.Mcp.Use(McpSecond);
        });
    }

    private sealed class EmptyHost : McpHost;
}
