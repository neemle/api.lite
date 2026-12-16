using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class VisibilityCallers
{
    internal sealed class Granting : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            Task.FromResult(userId == VisibilityHost.Granted && permission == VisibilityHost.Needed);
    }

    internal sealed class Throwing : IAuthorizer
    {
        internal const string Secret = "authorizer-store-password-in-text";

        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            throw new InvalidOperationException(Secret);
    }

    internal sealed class Counting : IAuthorizer
    {
        internal int Asked { get; private set; }

        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            Asked++;
            return Task.FromResult(true);
        }
    }

    internal static string? User(string caller) => caller == VisibilityHost.Anonymous ? null : caller;

    internal static async Task<string> ListAsync(McpHost host, string caller, IAuthorizer? authorizer)
    {
        var services = new ServiceCollection();
        if (authorizer is not null) services.AddSingleton(authorizer);
        await using var provider = services.BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var who = new McpCaller(User(caller));
        return await host.AnswerAsync(
            "tools/list", request.RootElement.Clone(), "1", who, provider, new ApiLiteOptions());
    }

    internal static string[] NamesOf(string wire)
    {
        using var document = JsonDocument.Parse(wire);
        return
        [
            .. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()!),
        ];
    }

    internal static async Task<string[]> NamesAsync(McpHost host, string caller, IAuthorizer? authorizer) =>
        NamesOf(await ListAsync(host, caller, authorizer));
}
