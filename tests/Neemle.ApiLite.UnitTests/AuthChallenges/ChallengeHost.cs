using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

internal static class ChallengeHost
{
    internal const string Rest = "rest";
    internal const string Mcp = "mcp";
    internal const string Legacy = WireText.LegacyEra;
    internal const string ModernEra = WireText.ModernEra;
    internal const string MetadataParameter = WireText.MetadataParameter;

    internal static MetadataProviders.Described Advertised(string name, FakeAuthStep step, params string[] scopes) =>
        new(OAuth(name, scopes), new FakeAuthenticationProvider(name, step));

    internal static MetadataProviders.Described Behaving(IAuthenticationProvider behaviour) =>
        new(OAuth("first", "read"), behaviour);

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
        ChainHost host, string surface, string era = Legacy, Action<HttpContext>? prepare = null)
    {
        var (path, method, contentType, body) = Target(surface);
        if (surface == Mcp && era == ModernEra) body = ModernMeta.Complete(body);
        return host.Send(path, method, contentType, body, context =>
        {
            if (surface == Mcp && era == ModernEra)
            {
                context.Request.Headers[VersionHeader] = Modern;
                context.Request.Headers[MethodHeader] = "tools/list";
            }

            prepare?.Invoke(context);
        });
    }

    internal static Task<(Task Request, HttpContext Context)> Begin(ChainHost host, string surface)
    {
        var (path, method, contentType, body) = Target(surface);
        return host.Begin(path, method, contentType, body);
    }

    private static AuthSchemeDescriptor OAuth(string name, params string[] scopes) =>
        MetadataProviders.OAuth2(MetadataProviders.Metadata(scopes: scopes), name);

    private static (string Path, string Method, string? ContentType, string Body) Target(string surface) =>
        surface == Rest
            ? (ChainHost.ProtectedPath, "GET", null, "")
            : ("/mcp", "POST", "application/json", ToolsList);
}
