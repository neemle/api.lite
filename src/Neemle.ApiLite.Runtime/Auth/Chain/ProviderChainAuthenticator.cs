using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The IAuthenticator AddApiLite registers (TryAdd). It is synchronous and never calls a provider: the awaited step
// (AuthChainStep) ran the providers before the generated code and left the outcome in HttpContext.Items. With no
// outcome there it answers null and leaves a Failed one, so the request is refused and a second call agrees; it never
// returns a subject it was not given and never invents an anonymous caller. The one exception is a host with no Auth
// configuration at all (UC-034): the step left no outcome but attached a holder, and the facade asks the host's own
// authenticator through it, lazily and memoized per request.
internal sealed class ProviderChainAuthenticator : IAuthenticator
{
    public string? Authenticate(HttpContext ctx) => Caller(ctx)?.UserId;

    // The MCP view: an outcome in which every provider passed is an anonymous caller (a null UserId), which a string
    // cannot say. Challenge, Failed and no outcome are null: refused.
    internal McpCaller? Caller(HttpContext ctx)
    {
        var outcome = ChainStash.Read(ctx);
        if (outcome is null)
        {
            // A host with no Auth configuration: its own authenticator is asked now, once per request, and only when a
            // protected site asks. A throw reaches the caller, as it always did.
            if (LegacyAuthenticatorHolder.Of(ctx) is { } holder) return holder.Caller(ctx);
            ChainStash.Write(ctx, ChainOutcome.Failed);
            return null;
        }

        return outcome.Verdict switch
        {
            ChainVerdict.Authenticated => new McpCaller(outcome.Principal!.Subject, outcome.Principal),
            ChainVerdict.Anonymous => new McpCaller(null),
            _ => null,
        };
    }
}
