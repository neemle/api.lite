using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateFailClosedTests
{
    public static TheoryData<string> Types => Failures.Types;

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] a registry entry whose permission question makes the authorizer "
                          + "throw ANY exception type is refused 'Forbidden' on the call path, its handler never "
                          + "runs, and no exception text or type name is on the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_authorizer_refuses_a_registry_call(string type)
    {
        McpSecurityFixtures.Reset();
        await using var world = new RuntimeWorld(StubAuthorizer.Throwing(Failures.Of(type)));
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));
        var host = new VisibilityHost(Specs(), Rows());

        foreach (var arguments in new[] { RuntimeFixture.Valid, RuntimeFixture.Malformed })
        {
            var wire = await world.CallAsync(host, Granted, RuntimeEntries.Guarded, arguments);

            Assert.Equal("Forbidden", McpSecurityHarness.Read(wire).Text);
            Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
            Assert.DoesNotContain(type, wire, StringComparison.Ordinal);
        }

        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3 AC9] over HTTP, both eras, a throwing authorizer on a registry "
                          + "entry answers 200 with the refusal, not a server error, and no exception text")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_throwing_authorizer_is_a_refusal_over_http(bool modern)
    {
        McpSecurityFixtures.Reset();
        await using var rig = await RuntimeRig.StartAsync(
            Registration(Specs(), Rows()),
            services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                .AddSingleton<IAuthorizer>(StubAuthorizer.Throwing(Failures.Of(nameof(InvalidOperationException)))));
        rig.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));

        var reply = await rig.CallAsync(modern, Granted, RuntimeEntries.Guarded, RuntimeFixture.Valid);

        Assert.Equal(200, reply.Status);
        Assert.Equal("Forbidden", reply.Text());
        Assert.DoesNotContain(Failures.Secret, reply.Body, StringComparison.Ordinal);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] an admission stage that throws ANY exception type is a refusal "
                          + "'Forbidden' for a registry entry the caller may call and for a denied caller who sends "
                          + "malformed arguments; the handler never runs and the text is not on the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_stage_is_a_refusal(string type)
    {
        McpSecurityFixtures.Reset();
        var stage = StubStage.Throwing(Failures.Of(type));
        await using var world = new RuntimeWorld(
            StubAuthorizer.Granting, configure: services => services.AddSingleton<IAdmissionStage>(stage));
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Signed, McpToolAccess.Authenticated));
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));
        var host = new VisibilityHost(Specs(), Rows());

        var allowed = await world.CallAsync(host, Plain, RuntimeEntries.Signed, RuntimeFixture.Valid);
        var denied = await world.CallAsync(host, Plain, RuntimeEntries.Guarded, RuntimeFixture.Malformed);

        Assert.Equal("Forbidden", McpSecurityHarness.Read(allowed).Text);
        Assert.Equal("Forbidden", McpSecurityHarness.Read(denied).Text);
        Assert.DoesNotContain(Failures.Secret, allowed + denied, StringComparison.Ordinal);
        Assert.Equal((2, 0), (stage.Asked, McpSecurityFixtures.Ran));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC3] when the REQUEST is cancelled while the authorizer fails, the "
                        + "registry call ends in cancellation instead of answering a refusal")]
    public async Task A_cancelled_request_is_not_a_refusal()
    {
        McpSecurityFixtures.Reset();
        using var source = new CancellationTokenSource();
        var authorizer = new StubAuthorizer((_, _) =>
        {
            source.Cancel();
            throw new InvalidOperationException(Failures.Secret);
        });
        await using var world = new RuntimeWorld(authorizer, aborted: source.Token);
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => world.CallAsync(new VisibilityHost(Specs(), Rows()), Granted, RuntimeEntries.Guarded));

        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC3] a registry call with VALID arguments whose authorizer fails after "
                        + "the REQUEST was cancelled ends in cancellation at the registry gate, not in a refusal")]
    public async Task The_gate_rethrows_cancellation_of_the_request()
    {
        McpSecurityFixtures.Reset();
        using var source = new CancellationTokenSource();
        var authorizer = new StubAuthorizer((_, _) =>
        {
            source.Cancel();
            throw new InvalidOperationException(Failures.Secret);
        });
        await using var world = new RuntimeWorld(authorizer, aborted: source.Token);
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => world.CallAsync(
            new VisibilityHost(Specs(), Rows()), Granted, RuntimeEntries.Guarded, RuntimeFixture.Valid));

        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC3] a host gate that fails after the REQUEST was cancelled ends the "
                        + "registry call in cancellation, not in a refusal")]
    public async Task The_host_gate_rethrows_cancellation_of_the_request()
    {
        McpSecurityFixtures.Reset();
        using var source = new CancellationTokenSource();
        await using var world = new RuntimeWorld(StubAuthorizer.Granting, aborted: source.Token);
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Gated, McpToolAccess.Public, _ =>
        {
            source.Cancel();
            throw new InvalidOperationException(Failures.Secret);
        }));

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => world.CallAsync(
            new VisibilityHost(Specs(), Rows()), Plain, RuntimeEntries.Gated, RuntimeFixture.Valid));

        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] a host gate that throws ANY exception type without the request "
                          + "being cancelled is the refusal 'Forbidden', its handler never runs, the text is not on "
                          + "the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_host_gate_is_a_refusal(string type)
    {
        McpSecurityFixtures.Reset();
        await using var world = new RuntimeWorld(StubAuthorizer.Granting);
        world.Registry.Add(RuntimeEntries.With(
            RuntimeEntries.Gated, McpToolAccess.Public, _ => throw Failures.Of(type)));

        var wire = await world.CallAsync(
            new VisibilityHost(Specs(), Rows()), Plain, RuntimeEntries.Gated, RuntimeFixture.Valid);

        Assert.Equal("Forbidden", McpSecurityHarness.Read(wire).Text);
        Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC3] an admission stage that fails after the REQUEST was cancelled "
                        + "ends the registry call in cancellation, not in a refusal")]
    public async Task The_stage_consult_rethrows_cancellation_of_the_request()
    {
        McpSecurityFixtures.Reset();
        using var source = new CancellationTokenSource();
        var stage = new StubStage(() =>
        {
            source.Cancel();
            throw new InvalidOperationException(Failures.Secret);
        });
        await using var world = new RuntimeWorld(
            StubAuthorizer.Granting, aborted: source.Token,
            configure: services => services.AddSingleton<IAdmissionStage>(stage));
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Signed, McpToolAccess.Authenticated));

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => world.CallAsync(
            new VisibilityHost(Specs(), Rows()), Plain, RuntimeEntries.Signed, RuntimeFixture.Valid));

        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal((1, 0), (stage.Asked, McpSecurityFixtures.Ran));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] a throwing authorizer on a generated tool the caller sends "
                          + "malformed arguments to is refused 'Forbidden' before the validation answer, for any "
                          + "exception type")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_authorizer_refuses_a_generated_call_with_bad_arguments(string type)
    {
        McpSecurityFixtures.Reset();
        await using var rig = await RuntimeRig.StartAsync(
            RuntimeFixture.Registration,
            services =>
            {
                RuntimeFixture.Declared(services);
                services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                    .AddSingleton<IAuthorizer>(StubAuthorizer.Throwing(Failures.Of(type)));
            });

        var reply = await rig.CallAsync(modern: true, Granted, Guarded, RuntimeFixture.Malformed);

        Assert.Equal(200, reply.Status);
        Assert.Equal("Forbidden", reply.Text());
        Assert.DoesNotContain(Failures.Secret, reply.Body, StringComparison.Ordinal);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }
}
