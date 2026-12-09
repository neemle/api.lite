using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackMcpHost : IAsyncDisposable
{
    private const string LoopbackAnyPort = "http://127.0.0.1:0";
    private const string LoopbackAnyTlsPort = "https://127.0.0.1:0";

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

    public static Task<LoopbackMcpHost> StartAsync(Action<WebApplication> routes, LoopbackTls useTls) =>
        StartAsync(_ => { }, routes, useTls);

    public static async Task<LoopbackMcpHost> StartAsync(
        Action<IServiceCollection> services, Action<WebApplication> routes, LoopbackTls? useTls = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        if (useTls is null)
            builder.WebHost.UseUrls(LoopbackAnyPort);
        else
            ServeTls(builder, useTls);
        services(builder.Services);
        var app = builder.Build();
        routes(app);
        await app.StartAsync();
        return new LoopbackMcpHost(app);
    }

    private static void ServeTls(WebApplicationBuilder builder, LoopbackTls tls)
    {
        builder.WebHost.UseUrls(LoopbackAnyTlsPort);
        builder.WebHost.ConfigureKestrel(
            kestrel => kestrel.ConfigureHttpsDefaults(https => https.ServerCertificate = tls.Certificate));
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
