using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpVisibleTools
{
    internal static IEnumerable<IMcpVisibilityHook> Hooks(IServiceProvider? services) =>
        services?.GetServices<IMcpVisibilityHook>() ?? [];

    internal static bool Hooked(IServiceProvider? services)
    {
        try
        {
            return Hooks(services).Any();
        }
        catch (Exception)
        {
            return true;
        }
    }

    internal static async Task<IReadOnlySet<string>> HiddenAsync(McpVisibleRequest request)
    {
        var visible = new List<string>();
        foreach (var tool in request.View.Tools)
            if (await ListedAsync(request, request.Invocation(tool.Name))) visible.Add(tool.Name);
        var kept = await KeptAsync(request, visible);
        return request.View.Tools.Select(tool => tool.Name).Where(name => !kept.Contains(name))
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static Task<bool> ListedAsync(McpVisibleRequest request, McpToolInvocation call)
    {
        if (request.View.Runtime(call.Name)?.Security is { } security)
            return McpVisibility.Listed(security.Access, security.Gate is not null, call, request.Memo);
        return request.Rows.TryGetValue(call.Name, out var row)
            ? McpVisibility.Listed(row.Access, row.ResourceBound, call, request.Memo)
            : Task.FromResult(true);
    }

    internal static async Task<IReadOnlySet<string>> KeptAsync(McpVisibleRequest request, IReadOnlyList<string> visible)
    {
        IReadOnlyList<string> kept = visible;
        try
        {
            foreach (var hook in Hooks(request.Services).ToArray())
            {
                var returned = (await hook.FilterAsync(request.Caller, [.. kept], request.Token)).ToHashSet();
                kept = [.. kept.Where(returned.Contains)];
            }
        }
        catch (Exception)
        {
            request.Token.ThrowIfCancellationRequested();
            kept = [.. visible.Where(request.OpenToAll)];
        }

        return kept.ToHashSet(StringComparer.Ordinal);
    }
}
