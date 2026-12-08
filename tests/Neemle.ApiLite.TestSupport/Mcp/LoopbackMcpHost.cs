using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackMcpHost : IAsyncDisposable
{
    private const string LoopbackAnyPort = "http://127.0.0.1:0";

    private readonly WebApplication _app;

    private LoopbackMcpHost(WebApplication app)
    {
        _app = app;
        ListeningAddresses = [.. app.Urls];
        BaseAddress = new Uri(ListeningAddresses.Single());
    }

    public Uri BaseAddress { get; }

    public IReadOnlyList<string> ListeningAddresses { get; }

    public IServiceProvider Services => _app.Services;

    public static Task<LoopbackMcpHost> StartAsync(Action<WebApplication> routes) => StartAsync(_ => { }, routes);

    public static async Task<LoopbackMcpHost> StartAsync(
        Action<IServiceCollection> services, Action<WebApplication> routes)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(LoopbackAnyPort);
        services(builder.Services);
        var app = builder.Build();
        routes(app);
        await app.StartAsync();
        return new LoopbackMcpHost(app);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
