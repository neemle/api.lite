using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite;

// The caller check of one protocol surface (Architecture Decision v3 on APIL-144, D7): REST's own provider step, asked
// with the operation's [Authorize(Scheme)] list, so that the surface's providers, its provider timeout and the legacy
// rule are REST's. It is built once, at start-up, and reads the surface's providers then.
//
// A refusal is returned as the CallResult the protocol writes in its own frame, with REST's text; the challenge header
// is already on the response, set as REST's 401 writer sets it. A protocol that gets a refusal calls no operation.
// As on REST, a provider that reads the request body leaves it where the next reader needs it: a protocol that reads
// the body after CheckAsync buffers it before the call and reads it from its start.
//
// gRPC names the operation in the path and calls RequireAsync or StoreAsync before it reads the body. SOAP may have to
// check before it knows the operation: CheckAsync, then RequireAsync or StoreAsync once it knows it. A provider is
// asked once per request, whichever of them asks first.
internal sealed class ProtocolAuthentication(AuthSurface surface, ApiLiteAuthOptions auth)
{
    private readonly AuthChainStep step = new(
        surface, auth.On(surface).Providers, auth.ProviderTimeout, walksAlongsideHost: !auth.LegacyApplies);

    // Before the operation is known, where every operation of the service needs a caller. `lists` holds the scheme list
    // of each operation, in the service's order (null is every provider). Null: one of them accepts the caller, and
    // nothing is stored. Else the refusal, with the first list's challenge.
    internal async Task<CallResult?> CheckAsync(HttpContext ctx, IReadOnlyList<string?> lists)
    {
        ProviderWalk.KeepAnswers(ctx);
        // A provider may write the challenge header itself. Each list is walked from the header as it was, so that a
        // refusal carries what the first list's walk left and an accepted check leaves nothing.
        var headers = ctx.Response.Headers;
        var found = headers.WWWAuthenticate;
        (ChainOutcome Outcome, StringValues Header)? first = null;
        foreach (var list in lists.Distinct(StringComparer.Ordinal))
        {
            headers.WWWAuthenticate = found;
            var refusal = await step.RefusalAsync(ctx, list);
            if (refusal is null)
            {
                headers.WWWAuthenticate = found;
                return null;
            }

            first ??= (refusal, headers.WWWAuthenticate);
        }

        // A refusal only, never a principal: the request ends here.
        headers.WWWAuthenticate = first?.Header ?? found;
        step.Refuse(ctx, first?.Outcome ?? ChainOutcome.Failed);
        return Refusal(ctx);
    }

    // The operation is known and needs no caller: the walk over its list is stored, as REST's step stores it.
    internal async Task StoreAsync(HttpContext ctx, string? schemes)
    {
        // A provider asked only now reads the body from its start, where the protocol buffered it.
        if (ctx.Request.Body.CanSeek) ctx.Request.Body.Position = 0;
        await step.RunAsync(ctx, schemes);

        // A host with no Auth configuration stores nothing: its authenticator is asked later, and a list that does not
        // name it must not let it answer. REST cannot start with such a list.
        if (ChainStash.Read(ctx) is null && !AuthChainStep.HostMayServe(schemes))
        {
            ChainStash.Write(ctx, ChainOutcome.Failed);
        }
    }

    // The operation is known and needs a caller: stored as above; null when the IAuthenticator names one, which is what
    // the generated REST action asks, else the refusal.
    internal async Task<CallResult?> RequireAsync(HttpContext ctx, string? schemes)
    {
        await StoreAsync(ctx, schemes);
        return ctx.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(ctx) is null ? Refusal(ctx) : null;
    }

    private static CallResult Refusal(HttpContext ctx)
    {
        if (ChainStash.ChallengeOf(ctx) is { } challenge)
        {
            ctx.Response.Headers.WWWAuthenticate = challenge.Render();
        }

        return new CallResult(CallStatus.Unauthenticated) { Text = ApiHelpers.UnauthorizedText };
    }
}
