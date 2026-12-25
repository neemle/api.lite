using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class FakeSchemeScripts
{
    private readonly ConcurrentDictionary<string, Func<HttpContext, Task<AuthenticateResult>>> scripts = new();
    private readonly ConcurrentDictionary<string, int> calls = new();
    private int challenges;

    public int Challenges => Volatile.Read(ref challenges);

    public int Calls(string scheme) => calls.GetValueOrDefault(scheme);

    public FakeSchemeScripts On(string scheme, Func<HttpContext, Task<AuthenticateResult>> script)
    {
        scripts[scheme] = script;
        return this;
    }

    public FakeSchemeScripts On(string scheme, AuthenticateResult result) => On(scheme, _ => Task.FromResult(result));

    public FakeSchemeScripts Signs(string scheme, params (string Type, string Value)[] claims) =>
        On(scheme, Success(scheme, claims));

    public IServiceCollection AddTo(IServiceCollection services, params string[] schemes)
    {
        services.AddSingleton(this);
        var authentication = services.AddAuthentication();
        foreach (var scheme in schemes)
        {
            authentication.AddScheme<AuthenticationSchemeOptions, FakeSchemeHandler>(scheme, _ => { });
        }

        return services;
    }

    public static AuthenticateResult Success(string scheme, params (string Type, string Value)[] claims) =>
        Success(scheme, new ClaimsPrincipal(Identity(claims)));

    public static AuthenticateResult Success(string scheme, ClaimsPrincipal principal) =>
        AuthenticateResult.Success(new AuthenticationTicket(principal, scheme));

    public static ClaimsIdentity Identity(params (string Type, string Value)[] claims) =>
        new(claims.Select(c => new Claim(c.Type, c.Value)), "fake");

    internal Task<AuthenticateResult> Run(string scheme, HttpContext context)
    {
        calls.AddOrUpdate(scheme, 1, (_, seen) => seen + 1);
        return scripts.TryGetValue(scheme, out var script)
            ? script(context)
            : Task.FromResult(AuthenticateResult.NoResult());
    }

    internal void Challenged() => Interlocked.Increment(ref challenges);
}
