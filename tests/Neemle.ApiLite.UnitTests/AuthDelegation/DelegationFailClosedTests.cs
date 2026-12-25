using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DelegationFailClosedTests
{
    private const string Sentinel = "SENTINEL-HANDLER-TEXT-9a3e";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly ManualTimeProvider time = new();
    private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<AuthenticateResult> release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int ran;

    [Fact(DisplayName = "[SEC][UC-031] on a scheme ASP.NET does not run by itself a throwing handler is 401: the "
        + "action does not run, no later provider is asked and no handler text or challenge is sent")]
    public async Task A_throwing_handler_is_refused()
    {
        var scripts = new FakeSchemeScripts().On(Jwt, _ => throw new InvalidOperationException(Sentinel));
        var later = Later();
        await using var host = await NotDefault(scripts, later);
        using var client = Client(host);

        using var response = await client.GetAsync(Protected);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(Sentinel, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(response.Headers.WwwAuthenticate);
        Assert.Equal((0, 0, 1), (ran, later.Calls, scripts.Calls(Jwt)));
    }

    [Fact(DisplayName = "[SEC][UC-031] on such a scheme a handler that does not finish inside ProviderTimeout is 401 "
        + "at the bound; it keeps running and its late success runs nothing")]
    public async Task A_hanging_handler_is_refused_at_the_bound()
    {
        var scripts = new FakeSchemeScripts().On(Jwt, _ => Gated());
        var later = Later();
        await using var host = await NotDefault(scripts, later);
        using var client = Client(host);

        var request = client.GetAsync(Protected);
        await entered.Task;
        time.Advance(Bound - Tick);
        Assert.False(await Finishes(request));
        time.Advance(Tick);
        using var response = await request;

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        release.SetResult(FakeSchemeScripts.Success(Jwt, ("sub", User)));
        await completed.Task;
        Assert.Equal((0, 0), (ran, later.Calls));
    }

    [Theory(DisplayName = "[SEC][UC-031] on such a scheme a handler that blocks its thread is not interrupted; a "
        + "success it gives at the bound is refused with 401, one tick before it is accepted")]
    [InlineData(0, HttpStatusCode.Unauthorized, 0)]
    [InlineData(1, HttpStatusCode.OK, 1)]
    public async Task A_blocking_handler_is_refused_at_the_bound(int ticksShort, HttpStatusCode status, int runs)
    {
        using var unblock = new ManualResetEventSlim();
        var scripts = new FakeSchemeScripts().On(Jwt, _ => Blocked(unblock));
        var later = Later();
        await using var host = await NotDefault(scripts, later);
        using var client = Client(host);

        var request = client.GetAsync(Protected);
        await entered.Task;
        time.Advance(Bound - (Tick * ticksShort));
        Assert.False(await Finishes(request));
        unblock.Set();
        using var response = await request;

        Assert.Equal(status, response.StatusCode);
        Assert.Equal((runs, 0), (ran, later.Calls));
    }

    [Theory(DisplayName = "[SEC][UC-031] on the default authenticate scheme a throwing handler gives the host's error, "
        + "not 401, and the action does not run")]
    [InlineData("named")]
    [InlineData("only")]
    public async Task A_throwing_default_scheme_is_the_hosts_error(string how)
    {
        var scripts = new FakeSchemeScripts().On(Jwt, _ => throw new InvalidOperationException(Sentinel));
        await using var host = await Default(scripts, how);
        using var client = Client(host);

        using var response = await client.GetAsync(Protected);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(0, ran);
    }

    [Theory(DisplayName = "[SEC][UC-031] on the default authenticate scheme ProviderTimeout does not bound the "
        + "handler: a late success is accepted and the handler ran once")]
    [InlineData("named")]
    [InlineData("only")]
    public async Task A_slow_default_scheme_is_not_bounded(string how)
    {
        var scripts = new FakeSchemeScripts().On(Jwt, _ => Gated());
        await using var host = await Default(scripts, how);
        using var client = Client(host);

        var request = client.GetAsync(Protected);
        await entered.Task;
        time.Advance(Bound * 100);
        Assert.False(await Finishes(request));
        release.SetResult(FakeSchemeScripts.Success(Jwt, ("sub", User)));
        using var response = await request;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ran:" + User, await response.Content.ReadAsStringAsync());
        Assert.Equal((1, 1), (ran, scripts.Calls(Jwt)));
    }

    private Task<AuthenticateResult> Blocked(ManualResetEventSlim unblock)
    {
        entered.SetResult();
        unblock.Wait(TimeSpan.FromSeconds(30));
        return Task.FromResult(FakeSchemeScripts.Success(Jwt, ("sub", User)));
    }

    private async Task<AuthenticateResult> Gated()
    {
        entered.SetResult();
        var answer = await release.Task;
        completed.SetResult();
        return answer;
    }

    private async Task<LoopbackMcpHost> NotDefault(FakeSchemeScripts scripts, IAuthenticationProvider later)
    {
        var host = await Serve(
            services => scripts.AddTo(services, Jwt, Decoy).AddSingleton<TimeProvider>(time),
            options => options.Auth.Rest.Use(Provider()).Use(later),
            () => Interlocked.Increment(ref ran));
        var schemes = host.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Null(await schemes.GetDefaultAuthenticateSchemeAsync());
        return host;
    }

    private async Task<LoopbackMcpHost> Default(FakeSchemeScripts scripts, string how)
    {
        var host = await Serve(
            services =>
            {
                scripts.AddTo(services, how == "only" ? [Jwt] : [Jwt, Decoy]).AddSingleton<TimeProvider>(time);
                if (how == "named") services.Configure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = Jwt);
            },
            options => options.Auth.Rest.Use(Provider()),
            () => Interlocked.Increment(ref ran));
        var schemes = host.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Equal(Jwt, (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name);
        return host;
    }

    private static FakeAuthenticationProvider Later() =>
        new("later", FakeAuthStep.Authenticated(new AuthPrincipal(User, "later", CredentialKind.Bearer)));

    private static HttpClient Client(LoopbackMcpHost host) =>
        new() { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };

    private static async Task<bool> Finishes(Task task) =>
        await Task.WhenAny(task, Task.Delay(TimeSpan.FromMilliseconds(300))) == task;
}
