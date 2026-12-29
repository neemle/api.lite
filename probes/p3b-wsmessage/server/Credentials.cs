// APIL-228 (probe, never merge): test credentials and who judges them. A token is valid when it starts with "probe-" and
// was not revoked; the client makes the tokens and revokes them over a plain request.
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Neemle.ApiLite;

static class Credentials
{
    public const string Scheme = "probe";
    public const string Subject = "8d7f0b52-1c1e-4b7a-9f5e-000000000228";

    private static readonly ConcurrentDictionary<string, bool> Revoked = new(StringComparer.Ordinal);

    public static bool Valid(string token) =>
        token.StartsWith("probe-", StringComparison.Ordinal) && !Revoked.ContainsKey(token);

    public static Task RevokeAsync(HttpContext context)
    {
        Revoked[context.Request.Headers["x-revoke"].ToString()] = true;
        Console.WriteLine("probe: a credential was revoked");
        return Task.CompletedTask;
    }

    public static IAuthenticationProvider Pat() => new PatAuthenticationProvider((token, _) =>
        ValueTask.FromResult<PatIdentity?>(Valid(token) ? new PatIdentity(Subject, "id-of-" + token) : null));

    public static IAuthenticationProvider Delegated() =>
        new AspNetAuthenticationProvider(Scheme, new AuthSchemeDescriptor(Scheme, OpenApiSecuritySchemeObject.Http("bearer")));
}

sealed class ProbeHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var valid = Credentials.Valid(header["Bearer ".Length..]);
        Console.WriteLine($"probe: handler asked on port {Context.Connection.LocalPort}: {(valid ? "valid" : "revoked")}");
        if (!valid)
        {
            return Task.FromResult(AuthenticateResult.Fail("revoked"));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Credentials.Subject)], Scheme.Name);
        return Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

// The authenticator a host writes over the authentication middleware: it reads what the middleware left in User.
sealed class UserClaimAuthenticator : IAuthenticator
{
    public string? Authenticate(HttpContext ctx) =>
        ctx.User.Identity?.IsAuthenticated == true ? ctx.User.FindFirst(ClaimTypes.NameIdentifier)?.Value : null;
}
