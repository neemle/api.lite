using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-146 AC4, AC5, AC6 (REST half): the awaited step, its chain semantics, its fail-closed set and its time bound,
// through the real MapApiLite and the endpoints it produced.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainStepTests
{
    // An hour: a chain that read the wall clock would not time out inside the per-test timeout.
    private static readonly TimeSpan Bound = TimeSpan.FromHours(1);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private static FakeAuthenticationProvider Fake(string name, params FakeAuthStep[] steps) => new(name, steps);

    private static ChainHost Rest(TimeProvider? time, params IAuthenticationProvider[] providers) =>
        ChainHost.Start(o =>
        {
            o.Auth.ProviderTimeout = Bound;
            foreach (var provider in providers) o.Auth.Rest.Use(provider);
        }, time, mcp: false);

    private static void AssertRefused(ChainReply reply, ChainHost host)
    {
        Assert.Equal(401, reply.Status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
        Assert.Null(reply.Challenge);
        Assert.Equal(0, host.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC4] the step returns an incomplete task while its provider is pending, and the request completes only after the provider does", Timeout = 20000)]
    public async Task The_request_is_in_flight_while_the_provider_is_pending()
    {
        var source = new TaskCompletionSource<AuthResult>();
        var provider = Fake("a", FakeAuthStep.Await(source));
        var host = Rest(null, provider);

        var (request, _) = await host.Begin(ChainHost.ProtectedPath);

        Assert.False(request.IsCompleted);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(0, host.Ran);

        source.SetResult(AuthResult.Authenticated(ChainHost.Principal()));
        await request;

        Assert.Equal(1, host.Ran);
        Assert.Equal(ChainHost.Subject, host.RanAs);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC4] the step itself returns an incomplete task while the provider is pending (the step, not only the request)", Timeout = 20000)]
    public async Task The_step_returns_an_incomplete_task()
    {
        var source = new TaskCompletionSource<AuthResult>();
        var host = Rest(null, Fake("a", FakeAuthStep.Await(source)));
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;
        var context = new DefaultHttpContext { RequestServices = host.Services };
        var returned = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);

        // On a pool thread: a step that blocked on its provider would never return its task, and this wait would hang
        // under the per-test timeout.
        _ = Task.Run(() => returned.SetResult(step.RunAsync(context)));
        var running = await returned.Task;

        Assert.False(running.IsCompleted);
        source.SetResult(AuthResult.Authenticated(ChainHost.Principal()));
        await running;
        Assert.Equal(ChainVerdict.Authenticated, ChainStash.Read(context)!.Verdict);
    }

    public static TheoryData<string> FailClosed => new() { "throws", "faults", "failed", "undefined kind", "no answer" };

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC5] a provider that throws, faults, fails, answers an undefined kind or answers nothing gives 401, never runs the action, never falls through to the next provider and never to anonymous")]
    [MemberData(nameof(FailClosed))]
    public async Task A_failing_provider_fails_closed(string how)
    {
        var first = how switch
        {
            "throws" => Fake("a", FakeAuthStep.Throw(new InvalidOperationException("boom"))),
            "faults" => Fake("a", FakeAuthStep.Fault(new InvalidOperationException("boom"))),
            "failed" => Fake("a", FakeAuthStep.Failed()),
            "undefined kind" => (IAuthenticationProvider)ScriptedProvider.Undefined(),
            _ => ScriptedProvider.NoAnswer(),
        };
        var next = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal("other")));
        var host = Rest(null, first, next);

        var reply = await host.Send(ChainHost.ProtectedPath);

        AssertRefused(reply, host);
        Assert.Equal(0, next.Calls);
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(reply.Context)!.Verdict);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC6] a Challenge from provider a ends the walk: b is not asked, and the 401 carries a's challenge")]
    public async Task A_challenge_is_terminal()
    {
        var a = Fake("a", FakeAuthStep.Challenge(ChainHost.Bearer("invalid_token")));
        var b = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal()));
        var host = Rest(null, a, b);

        var reply = await host.Send(ChainHost.ProtectedPath);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer realm=\"chain\", error=\"invalid_token\"", reply.Challenge);
        Assert.Equal(0, host.Ran);
        Assert.Equal(0, b.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC6] Anonymous from a passes to b, and b's identity is the caller")]
    public async Task Anonymous_passes_to_the_next_provider()
    {
        var a = Fake("a", FakeAuthStep.Anonymous());
        var b = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal("user-b")));
        var host = Rest(null, a, b);

        var reply = await host.Send(ChainHost.ProtectedPath);

        Assert.Equal(200, reply.Status);
        Assert.Equal("user-b", host.RanAs);
        Assert.Equal((1, 1), (a.Calls, b.Calls));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC6] two credentials in two carriers resolve by list order: swapped, the other identity answers, and the later provider is not asked")]
    [InlineData(false, "user-a")]
    [InlineData(true, "user-b")]
    public async Task The_list_order_decides(bool swapped, string expected)
    {
        var a = Fake("a", FakeAuthStep.Authenticated(ChainHost.Principal("user-a")));
        var b = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal("user-b")));
        var host = swapped ? Rest(null, b, a) : Rest(null, a, b);

        await host.Send(ChainHost.ProtectedPath);

        Assert.Equal(expected, host.RanAs);
        Assert.Equal(1, a.Calls + b.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC9] every provider Anonymous leaves no REST caller: 401 with no challenge, every provider asked once, the action never runs")]
    public async Task All_anonymous_is_no_caller_on_a_protected_action()
    {
        var a = Fake("a");
        var b = Fake("b");
        var host = Rest(null, a, b);

        var reply = await host.Send(ChainHost.ProtectedPath);

        AssertRefused(reply, host);
        Assert.Equal((1, 1), (a.Calls, b.Calls));
        Assert.Equal(ChainVerdict.Anonymous, ChainStash.Read(reply.Context)!.Verdict);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146] an unprotected action is served whatever the providers decide")]
    public async Task An_unprotected_action_is_served()
    {
        var host = Rest(null, Fake("a", FakeAuthStep.Failed()));

        var reply = await host.Send(ChainHost.OpenPath);

        Assert.Equal(200, reply.Status);
        Assert.Equal(1, host.OpenRan);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] the chain runs once per request: a second run of the step on the same request asks no provider")]
    public async Task The_step_runs_once_per_request()
    {
        var provider = Fake("a", FakeAuthStep.Authenticated(ChainHost.Principal()));
        var host = Rest(null, provider);
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;
        var context = new DefaultHttpContext { RequestServices = host.Services };

        await step.RunAsync(context);
        await step.RunAsync(context);

        Assert.Equal(1, provider.Calls);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146] the step asks no provider when the request's IAuthenticator is a host's own")]
    public async Task A_host_authenticator_is_left_alone()
    {
        var provider = Fake("a", FakeAuthStep.Failed());
        var host = ChainHost.Start(_ => { }, host: new Own("host-user"), rest: false, protectedMcp: false);
        var step = new AuthChainStep(AuthSurface.Rest, [provider], Bound);
        var context = new DefaultHttpContext { RequestServices = host.Services };

        await step.RunAsync(context);

        Assert.Equal(0, provider.Calls);
        Assert.Null(ChainStash.Read(context));
    }

    // A request that never completes is the failure to detect, and the framework's timeout covers a Fact and not a row of a
    // Theory: the three offsets from the bound are three Facts.
    private const string BoundText = "[SEC][UC-029] [APIL-146 AC5] a provider that has not answered when the bound passes is Failed: ";

    [Fact(DisplayName = BoundText + "one tick before the bound the request is still pending", Timeout = 20000)]
    public Task The_request_is_pending_one_tick_before_the_bound() => AtTheBound(-1, timedOut: false);

    [Fact(DisplayName = BoundText + "at the bound the request is 401", Timeout = 20000)]
    public Task The_request_is_refused_at_the_bound() => AtTheBound(0, timedOut: true);

    [Fact(DisplayName = BoundText + "one tick after the bound the request is 401", Timeout = 20000)]
    public Task The_request_is_refused_one_tick_after_the_bound() => AtTheBound(1, timedOut: true);

    private static async Task AtTheBound(int ticksFromBound, bool timedOut)
    {
        var time = new ManualTimeProvider();
        var provider = ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>());
        var next = Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal()));
        var host = Rest(time, provider, next);

        var (request, context) = await host.Begin(ChainHost.ProtectedPath);
        time.Advance(Bound + Tick * ticksFromBound);
        if (!timedOut)
        {
            Assert.False(await Settle.Becomes(() => request.IsCompleted));
            Assert.Equal(0, host.Ran);
            time.Advance(Tick);
        }

        await request;

        AssertRefused(new ChainReply(context), host);
        Assert.Equal(0, next.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] a provider that honours its token is cut off at the bound too, and its token is the one that fires", Timeout = 20000)]
    public async Task A_provider_that_honours_its_token_is_cut_off()
    {
        var time = new ManualTimeProvider();
        var source = new TaskCompletionSource<AuthResult>();
        var host = Rest(time, Fake("a", FakeAuthStep.Await(source)));

        var (request, context) = await host.Begin(ChainHost.ProtectedPath);
        time.Advance(Bound - Tick);
        Assert.False(request.IsCompleted);
        time.Advance(Tick);
        await request;

        AssertRefused(new ChainReply(context), host);
        Assert.True(source.Task.IsCanceled);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] the bound is per provider: two providers that each take 0.6 of it, then an identity, are still served", Timeout = 20000)]
    public async Task The_bound_is_not_the_whole_chain()
    {
        var time = new ManualTimeProvider();
        var first = new TaskCompletionSource<AuthResult>();
        var second = new TaskCompletionSource<AuthResult>();
        var b = Fake("b", FakeAuthStep.Await(second));
        var host = Rest(time, Fake("a", FakeAuthStep.Await(first)), b);

        var (request, _) = await host.Begin(ChainHost.ProtectedPath);
        time.Advance(Bound * 0.6);
        first.SetResult(AuthResult.Anonymous());
        await Settle.Until(() => b.Calls == 1);
        time.Advance(Bound * 0.6);
        Assert.False(request.IsCompleted);
        second.SetResult(AuthResult.Authenticated(ChainHost.Principal()));
        await request;

        Assert.Equal(1, host.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] the chain reads the DI clock and no other: with the system clock in its place the manual advance would not time out", Timeout = 20000)]
    public async Task The_chain_is_driven_by_the_registered_time_provider()
    {
        var time = new ManualTimeProvider();
        var host = Rest(time, ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>()));

        var (request, _) = await host.Begin(ChainHost.ProtectedPath);
        Assert.False(await Settle.Becomes(() => request.IsCompleted));
        time.Advance(Bound);

        await request;
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] a late result of a provider that was given up on changes nothing and raises nothing", Timeout = 20000)]
    public Task A_late_result_is_dropped() => LateAnswer(fails: false);

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] a late failure of a provider that was given up on changes nothing and raises nothing", Timeout = 20000)]
    public Task A_late_failure_is_dropped() => LateAnswer(fails: true);

    private static async Task LateAnswer(bool fails)
    {
        var time = new ManualTimeProvider();
        var source = new TaskCompletionSource<AuthResult?>();
        var host = Rest(time, ScriptedProvider.Deaf(source));
        var (request, context) = await host.Begin(ChainHost.ProtectedPath);
        time.Advance(Bound);
        await request;

        if (fails) source.SetException(new InvalidOperationException("late"));
        else source.SetResult(AuthResult.Authenticated(ChainHost.Principal()));
        await Settle.Becomes(() => false);

        AssertRefused(new ChainReply(context), host);
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
        Assert.True(source.Task.IsCompleted);
    }

    // The late failure of a provider that was given up on is read by the drain. Without it the faulted task is collected
    // with its exception unread and the scheduler reports it: the row forces that collection and listens, by type, for
    // an exception only this row throws.
    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 F2] the late exception of a provider that was given up on is observed: no unobserved task exception of its type reaches the scheduler", Timeout = 60000)]
    public async Task A_late_exception_is_observed_by_the_drain()
    {
        var reported = 0;
        void Listen(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            foreach (var inner in e.Exception.Flatten().InnerExceptions)
                if (inner is LateSentinelException) Interlocked.Increment(ref reported);
        }

        TaskScheduler.UnobservedTaskException += Listen;
        try
        {
            var time = new ManualTimeProvider();
            var provider = new LateProvider();
            var host = Rest(time, provider);
            var (request, context) = await host.Begin(ChainHost.ProtectedPath);
            time.Advance(Bound);
            await request;
            provider.FailLate();

            for (var pass = 0; pass < 5; pass++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                await Task.Yield();
            }

            AssertRefused(new ChainReply(context), host);
            Assert.Equal(0, Volatile.Read(ref reported));
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Listen;
        }
    }

    private sealed class LateSentinelException : Exception;

    // Hands out a task it never completes on its own, ignoring its token; FailLate completes it with the sentinel and
    // drops every reference the test holds to it, in a method that is never inlined so that no local keeps it alive.
    private sealed class LateProvider : IAuthenticationProvider
    {
        private TaskCompletionSource<AuthResult>? source;

        public string Name => "late";

        public AuthSchemeDescriptor Descriptor { get; } = new("late", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            source = new TaskCompletionSource<AuthResult>();
            return source.Task;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void FailLate()
        {
            var held = source!;
            source = null;
            held.SetException(new LateSentinelException());
        }
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] an aborted request is Failed, never anonymous: the provider is cut off and the action does not run", Timeout = 20000)]
    public async Task An_aborted_request_fails_closed()
    {
        var abort = new CancellationTokenSource();
        var source = new TaskCompletionSource<AuthResult?>();
        var host = Rest(null, ScriptedProvider.Deaf(source), Fake("b", FakeAuthStep.Authenticated(ChainHost.Principal())));

        var (request, context) = await host.Begin(ChainHost.ProtectedPath, prepare: c => c.RequestAborted = abort.Token);
        Assert.False(request.IsCompleted);
        abort.Cancel();
        await request;

        AssertRefused(new ChainReply(context), host);
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
    }

    private sealed class Own(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }
}
