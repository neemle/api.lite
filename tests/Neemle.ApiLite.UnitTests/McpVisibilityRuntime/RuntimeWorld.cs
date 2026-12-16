using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class RuntimeWorld : IAsyncDisposable
{
    private readonly ServiceProvider provider;

    internal RuntimeWorld(
        IAuthorizer? authorizer = null, IMcpVisibilityHook[]? hooks = null, CancellationToken aborted = default,
        Action<IServiceCollection>? configure = null)
    {
        Registry = new InMemoryMcpToolRegistry(() => []);
        var services = new ServiceCollection();
        if (authorizer is not null) services.AddSingleton(authorizer);
        foreach (var hook in hooks ?? []) services.AddSingleton<IMcpVisibilityHook>(hook);
        services.AddSingleton<IMcpToolRegistry>(Registry);
        services.AddSingleton<IHttpContextAccessor>(
            new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted } });
        configure?.Invoke(services);
        provider = services.BuildServiceProvider();
    }

    internal InMemoryMcpToolRegistry Registry { get; }

    internal Task<string> ListAsync(McpHost host, string caller) =>
        Answer(host, caller, "tools/list", """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

    internal Task<string> CallAsync(McpHost host, string caller, string tool, string arguments = "{}") =>
        Answer(
            host, caller, "tools/call",
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);

    internal async Task<string[]> NamesAsync(McpHost host, string caller) =>
        VisibilityCallers.NamesOf(await ListAsync(host, caller));

    private async Task<string> Answer(McpHost host, string caller, string method, string body)
    {
        using var request = JsonDocument.Parse(body);
        return await host.AnswerAsync(
            method, request.RootElement.Clone(), "1", new McpCaller(VisibilityCallers.User(caller)), provider,
            new ApiLiteOptions());
    }

    public ValueTask DisposeAsync() => provider.DisposeAsync();
}
