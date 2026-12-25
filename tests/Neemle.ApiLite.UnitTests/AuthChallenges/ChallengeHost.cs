using Microsoft.AspNetCore.Http;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

internal static class ChallengeHost
{
    internal const string Rest = "rest";
    internal const string Mcp = "mcp";
    internal const string Legacy = "legacy";
    internal const string ModernEra = "modern";
    internal const string MetadataParameter =
        "resource_metadata=\"https://api.example/.well-known/oauth-protected-resource/mcp\"";

    internal static ChainHost Start(string surface, params IAuthenticationProvider[] providers) =>
        Start(surface, null, providers);

    internal static ChainHost Start(string surface, TimeProvider? time, params IAuthenticationProvider[] providers) =>
        ChainHost.Start(
            o =>
            {
                o.PublicBaseUrl = "https://api.example";
                var list = surface == Rest ? o.Auth.Rest : o.Auth.Mcp;
                foreach (var provider in providers) list.Use(provider);
            },
            time, rest: surface == Rest, mcp: surface == Mcp);

    internal static Task<ChainReply> Ask(
        ChainHost host, string surface, string era = Legacy, Action<HttpContext>? prepare = null) =>
        surface == Rest
            ? host.Send(ChainHost.ProtectedPath, prepare: prepare)
            : host.Send("/mcp", "POST", "application/json", ToolsList, context =>
            {
                if (era == ModernEra)
                {
                    context.Request.Headers[VersionHeader] = Modern;
                    context.Request.Headers[MethodHeader] = "tools/list";
                }

                prepare?.Invoke(context);
            });

    internal static async Task<(Task Request, HttpContext Context)> Begin(ChainHost host, string surface) =>
        surface == Rest
            ? await host.Begin(ChainHost.ProtectedPath)
            : await host.Begin("/mcp", "POST", "application/json", ToolsList);
}
