using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class EventsCoreRig : IDisposable
{
    private readonly ServiceProvider provider;

    internal EventsCoreRig(
        Action<McpOptions>? configure = null, IAuthorizer? authorizer = null,
        Action<IServiceCollection>? services = null)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = true;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push | McpEventDelivery.Webhook;
            LegacyPinHost.Configure(options);
            configure?.Invoke(options.Mcp);
        });
        if (authorizer is not null) collection.AddSingleton(authorizer);
        services?.Invoke(collection);
        provider = collection.BuildServiceProvider();
        provider.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
    }

    internal IServiceProvider Services => provider;

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal Task<(int Status, string Body)> ListAsync(string? user = null) => CallAsync("events/list", user);

    internal Task<(int Status, string Body)> DiscoverAsync() => CallAsync("server/discover", null);

    internal async Task<(int Status, string Body)> CallAsync(string method, string? user)
    {
        var context = new DefaultHttpContext { RequestServices = provider };
        using var response = new MemoryStream();
        context.Response.Body = response;
        using var request = JsonDocument.Parse($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}""");
        var found = provider.GetRequiredService<McpModernMethodTable>().TryGet(method, out var handler);
        Assert.True(found, method);
        var call = new McpModernCall(context, method, "1", request.RootElement, new McpCaller(user));
        await (await handler(call)).ExecuteAsync(context);
        return (context.Response.StatusCode, System.Text.Encoding.UTF8.GetString(response.ToArray()));
    }

    internal async Task<string> CapabilitiesAsync()
    {
        var reply = await DiscoverAsync();
        using var answer = JsonDocument.Parse(reply.Body);
        return answer.RootElement.GetProperty("result").GetProperty("capabilities").GetRawText();
    }

    internal static Action<IServiceCollection> WithoutRegistry =>
        services => services.RemoveAll<IMcpEventTypeRegistry>();

    public void Dispose() => provider.Dispose();
}
