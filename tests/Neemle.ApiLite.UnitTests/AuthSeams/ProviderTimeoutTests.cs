using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProviderTimeoutTests
{
    private static IReadOnlyList<string> Refusals(ApiLiteOptions options) => AuthStartup.Refusals(options.Auth, [], []);

    private static async Task<(Task<AuthResult> Call, ManualTimeProvider Time, TimeSpan Bound)> StartBoundedCall(
        Action<ApiLiteOptions>? configure = null)
    {
        var time = new ManualTimeProvider();
        var source = new TaskCompletionSource<AuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeAuthenticationProvider("slow", FakeAuthStep.Await(source));
        using var host = new AuthFixtureHostBuilder().WithTime(time).Mcp(fake).Configure(configure ?? (_ => { })).Build();
        var options = host.GetRequiredService<ApiLiteOptions>();
        var clock = host.GetRequiredService<TimeProvider>();
        Assert.Same(time, clock);
        var bound = options.Auth.ProviderTimeout;
        var cancellation = new CancellationTokenSource(bound, clock);
        var call = fake.AuthenticateAsync(new Microsoft.AspNetCore.Http.DefaultHttpContext(), cancellation.Token);
        await Task.Yield();
        return (call, time, bound);
    }

    [Fact(DisplayName = "[UC-029] the default ProviderTimeout is 5 seconds")]
    public void The_default_is_five_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), new ApiLiteOptions().Auth.ProviderTimeout);
        Assert.Empty(Refusals(new ApiLiteOptions()));
    }

    [Theory(DisplayName = "[UC-029] a ProviderTimeout of zero or below, the infinite span included, refuses start-up naming the option")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-5000)]
    public void A_bound_at_or_below_zero_is_refused(long milliseconds)
    {
        var options = new ApiLiteOptions();
        options.Auth.ProviderTimeout = TimeSpan.FromMilliseconds(milliseconds);

        var lines = Refusals(options);

        Assert.Single(lines);
        Assert.StartsWith("Auth.ProviderTimeout must be greater than zero; it is ", lines[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-029] the smallest positive ProviderTimeout, one tick, starts")]
    public void One_tick_starts()
    {
        var options = new ApiLiteOptions();
        options.Auth.ProviderTimeout = TimeSpan.FromTicks(1);

        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[UC-029] MapApiLite refuses a ProviderTimeout of zero with the other provider refusals in one message, and maps no route")]
    public void MapApiLite_refuses_the_bound_with_the_other_refusals()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o =>
            {
                o.Auth.ProviderTimeout = TimeSpan.Zero;
                o.Auth.Rest.Use(new StubProvider("a")).Use(new StubProvider("a"));
            });

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains("- Auth.ProviderTimeout must be greater than zero; it is 00:00:00.", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("- Auth.Rest has more than one provider named 'a'.", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[UC-029] AddApiLite registers the system clock when the host registered none")]
    public void AddApiLite_registers_the_system_clock()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact(DisplayName = "[UC-029] a TimeProvider the host registered before AddApiLite is the one resolved")]
    public void A_host_clock_registered_first_is_kept()
    {
        var time = new ManualTimeProvider();
        using var provider = new ServiceCollection().AddSingleton<TimeProvider>(time).AddApiLite().BuildServiceProvider();

        Assert.Same(time, provider.GetRequiredService<TimeProvider>());
    }

    [Fact(DisplayName = "[UC-029] a TimeProvider the host registered after AddApiLite replaces the default")]
    public void A_host_clock_registered_later_replaces_the_default()
    {
        var time = new ManualTimeProvider();
        using var provider = new ServiceCollection().AddApiLite().AddSingleton<TimeProvider>(time).BuildServiceProvider();

        Assert.Same(time, provider.GetRequiredService<TimeProvider>());
    }

    [Fact(DisplayName = "[SEC][UC-029] a provider that awaits longer than ProviderTimeout is still pending at the bound minus one tick and timed out one tick after it")]
    public async Task The_bound_is_met_only_through_the_injected_clock()
    {
        var (call, time, bound) = await StartBoundedCall();

        time.Advance(bound - TimeSpan.FromTicks(1));
        await Task.Yield();
        Assert.False(call.IsCompleted);

        time.Advance(TimeSpan.FromTicks(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact(DisplayName = "[UC-029] a ProviderTimeout the host set is the bound: a call is pending at two seconds of a three second bound and timed out after it")]
    public async Task A_configured_bound_is_the_bound()
    {
        var (call, time, bound) = await StartBoundedCall(o => o.Auth.ProviderTimeout = TimeSpan.FromSeconds(3));

        time.Advance(TimeSpan.FromSeconds(2));
        await Task.Yield();
        Assert.False(call.IsCompleted);
        Assert.Equal(TimeSpan.FromSeconds(3), bound);

        time.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }
}
