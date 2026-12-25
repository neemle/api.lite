using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class RecordingAuthenticationService : IAuthenticationService, IStartupFilter
{
    private const string InteractivePath = "/sign-in";
    private int authentications;
    private int challenges;
    private int signIns;
    private int signOuts;
    private int forbids;
    private int redirects;

    public int Authentications => Volatile.Read(ref authentications);

    public int Redirects => Volatile.Read(ref redirects);

    public (int Challenge, int SignIn, int SignOut, int Forbid) Interactions => (
        Volatile.Read(ref challenges), Volatile.Read(ref signIns),
        Volatile.Read(ref signOuts), Volatile.Read(ref forbids));

    public IServiceCollection AddTo(IServiceCollection services) =>
        services.AddSingleton<IAuthenticationService>(this).AddSingleton<IStartupFilter>(this);

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(Watched);
        next(app);
    };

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

    private Task Watched(HttpContext context, RequestDelegate next)
    {
        context.Response.OnStarting(() =>
        {
            var response = context.Response;
            if (response.StatusCode / 100 == 3 || response.Headers.Location.Count > 0)
            {
                Interlocked.Increment(ref redirects);
            }

            return Task.CompletedTask;
        });
        return next(context);
    }

    private static Task Interactive(HttpContext context, ref int calls)
    {
        Interlocked.Increment(ref calls);
        context.Response.Redirect(InteractivePath);
        return Task.CompletedTask;
    }
}
