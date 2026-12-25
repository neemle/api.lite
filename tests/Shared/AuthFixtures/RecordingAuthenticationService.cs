using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class RecordingAuthenticationService : IAuthenticationService
{
    private const string InteractivePath = "/sign-in";
    private int authentications;
    private int challenges;
    private int signIns;
    private int signOuts;
    private int forbids;

    public int Authentications => Volatile.Read(ref authentications);

    public (int Challenge, int SignIn, int SignOut, int Forbid) Interactions => (
        Volatile.Read(ref challenges), Volatile.Read(ref signIns),
        Volatile.Read(ref signOuts), Volatile.Read(ref forbids));

    public IServiceCollection AddTo(IServiceCollection services) => services.AddSingleton<IAuthenticationService>(this);

    public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
    {
        Interlocked.Increment(ref authentications);
        var decorated = ActivatorUtilities.CreateInstance<AuthenticationService>(context.RequestServices);
        return decorated.AuthenticateAsync(context, scheme);
    }

    public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        Interactive(context, ref challenges);

    public Task SignInAsync(
        HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) =>
        Interactive(context, ref signIns);

    public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        Interactive(context, ref signOuts);

    public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        Interactive(context, ref forbids);

    private static Task Interactive(HttpContext context, ref int calls)
    {
        Interlocked.Increment(ref calls);
        context.Response.Redirect(InteractivePath);
        return Task.CompletedTask;
    }
}
