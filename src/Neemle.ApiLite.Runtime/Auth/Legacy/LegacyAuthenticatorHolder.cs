using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The host's own IAuthenticator, held for one request. The step attaches it before it swaps the request's services for
// the decorator that answers the facade, so the original is read from the services as they were: never from the
// decorated ones, which would answer the facade and recurse into it. The holder asks the original at most once per
// request (an answer, a null included, is remembered; a throw is not, so it reaches the caller and the next ask is a
// fresh one), and it never calls the facade.
internal sealed class LegacyAuthenticatorHolder
{
    internal const string Scheme = "bearer";

    private static readonly object Key = new();

    private readonly IServiceProvider undecorated;
    private bool answered;
    private string? userId;

    private LegacyAuthenticatorHolder(IServiceProvider undecorated) => this.undecorated = undecorated;

    internal static LegacyAuthenticatorHolder Attach(HttpContext ctx, IServiceProvider undecorated)
    {
        var holder = new LegacyAuthenticatorHolder(undecorated);
        ctx.Items[Key] = holder;
        return holder;
    }

    internal static LegacyAuthenticatorHolder? Of(HttpContext ctx) =>
        ctx.Items.TryGetValue(Key, out var held) ? held as LegacyAuthenticatorHolder : null;

    // The principal of a user id the host authenticator named. A principal has a subject, so a blank id has none.
    internal static AuthPrincipal? PrincipalOf(string? userId) =>
        string.IsNullOrWhiteSpace(userId) ? null : new AuthPrincipal(userId, Scheme, CredentialKind.Bearer);

    internal string? Authenticate(HttpContext ctx)
    {
        if (answered) return userId;
        var original = undecorated.GetService<IAuthenticator>();
        // The facade is no host authenticator: with nothing else behind it there is no one to ask.
        var answer = (original is null or ProviderChainAuthenticator) ? null : original.Authenticate(ctx);
        userId = answer;
        answered = true;
        return answer;
    }

    // The MCP view of the same answer: the user id as it was said (a blank one is kept) and its principal, if it has one.
    internal McpCaller? Caller(HttpContext ctx) =>
        Authenticate(ctx) is { } id ? new McpCaller(id, PrincipalOf(id)) : null;
}
