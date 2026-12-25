// What this file shows
//   Who the caller is, decided by the application. The generated code asks IAuthenticator for the caller of every
//   [Authorize] action (and of every MCP call), and answers 401 when it returns null. The library ships no
//   authenticator on purpose: a default would let everyone in, so an application that declares [Authorize] without
//   registering one is refused at start-up by MapApiLite, which names the missing service (chapter 6 of --check).
//
// This one accepts a single fixed bearer token and maps it to a fixed user id. A real application reads its own
// sessions or tokens here; the generated code only needs the user id back as a string.
//
// DemoProviders, below, shows the other way: an ordered list of providers on each surface (--check chapters 10 and 11
// run it on a second host). REST takes a personal access token or the token above; MCP takes a personal access token
// or a sign-on token that an ASP.NET authentication handler of the demo's own accepts. The tokens are fixed demo values.
//
// CallerController (Caller.cs) takes [CurrentPat]: on MCP the parameter holds what DemoPatMapper, at the end of this
// file, makes of the personal access token of the call; on REST it is null.

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Neemle.ApiLite;

namespace ApiLiteDemo;

public sealed class DemoAuthenticator : IAuthenticator
{
    public const string Token = "demo-token";

    public static readonly Guid User = new("7d1f4c2a-0b9e-4e55-9a51-3c2f6b8d1e01");

    public string? Authenticate(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString() == "Bearer " + Token ? User.ToString() : null;
}

public static class DemoProviders
{
    public const string Pat = "pat_demo-personal-access";

    public const string Sso = "demo-sign-on";

    private const string SsoScheme = "demo-sso";

    public static void Configure(IServiceCollection services)
    {
        // The sign-on scheme must not be the default one, or ASP.NET runs its handler before the library does
        // (docs/authentication.md). A sole scheme becomes the default by itself, so a second one is registered.
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, DemoSsoHandler>(SsoScheme, null)
            .AddScheme<AuthenticationSchemeOptions, DemoUnusedHandler>("demo-unused", null);
        services.AddApiLite(o =>
        {
            // With a prefix the PAT provider takes only its own tokens and passes every other one on.
            var pat = new PatAuthenticationProvider(LookupAsync, new PatOptions { Prefix = "pat_" });
            o.Auth.Rest.Use(pat).UseRegisteredAuthenticator();
            o.Auth.Mcp.Use(pat).Use(new AspNetAuthenticationProvider(
                SsoScheme, new AuthSchemeDescriptor("sso", OpenApiSecuritySchemeObject.Http("bearer"))));
        });
        services.AddSingleton<IAuthenticator, DemoAuthenticator>();
        services.AddSingleton<IPatMapper<DemoPat>, DemoPatMapper>();
    }

    // The application's lookup. It compares in constant time; limiting how often a token may be guessed is also the
    // application's duty (docs/authentication.md).
    private static ValueTask<PatIdentity?> LookupAsync(string token, CancellationToken cancellationToken) =>
        ValueTask.FromResult<PatIdentity?>(
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(Pat))
                ? new PatIdentity(DemoAuthenticator.User.ToString(), "demo-pat-1")
                : null);
}

// A self-contained stand-in for a JWT or OpenID Connect handler, with no handler package. It refuses every request
// without its token, so on this demo's MCP surface a caller without a credential is answered 401.
public sealed class DemoSsoHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers.Authorization.ToString() != "Bearer " + DemoProviders.Sso)
            return Task.FromResult(AuthenticateResult.Fail("not the demo sign-on value"));
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, DemoAuthenticator.User.ToString())], Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}

// The second scheme of the demo. Nothing names it; with it registered, ASP.NET picks no default scheme by itself.
public sealed class DemoUnusedHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
        Task.FromResult(AuthenticateResult.NoResult());
}

// What a personal access token is to this application. The library never builds it: the application's mapper does.
public sealed record DemoPat(string Id);

public sealed class DemoPatMapper : IPatMapper<DemoPat>
{
    public PatMapping<DemoPat>? From(AuthPrincipal principal) =>
        new PatMapping<DemoPat>(principal.Subject, new DemoPat(principal.CredentialId ?? "unnamed"));
}
