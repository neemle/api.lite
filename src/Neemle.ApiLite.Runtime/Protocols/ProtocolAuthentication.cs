using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite;

internal sealed class ProtocolAuthentication(AuthSurface surface, ApiLiteAuthOptions auth)
{
    private readonly AuthChainStep step = new(
        surface, auth.On(surface).Providers, auth.ProviderTimeout, walksAlongsideHost: !auth.LegacyApplies);

    internal async Task<CallResult?> CheckAsync(HttpContext ctx, IReadOnlyList<string?> lists)
    {
        ProviderWalk.KeepAnswers(ctx);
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

        headers.WWWAuthenticate = first?.Header ?? found;
        step.Refuse(ctx, first?.Outcome ?? ChainOutcome.Failed);
        return Refusal(ctx);
    }

    internal async Task StoreAsync(HttpContext ctx, string? schemes)
    {
        if (ctx.Request.Body.CanSeek) ctx.Request.Body.Position = 0;
        await step.RunAsync(ctx, schemes);

        if (ChainStash.Read(ctx) is null && !AuthChainStep.HostMayServe(schemes))
        {
            ChainStash.Write(ctx, ChainOutcome.Failed);
        }
    }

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
