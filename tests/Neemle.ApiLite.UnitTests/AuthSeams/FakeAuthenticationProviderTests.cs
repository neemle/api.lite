using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FakeAuthenticationProviderTests
{
    private const string Sentinel = "sentinel-credential-7f3a91c2";

    private static readonly AuthPrincipal Caller = new("user-1", "fake", CredentialKind.Bearer);

    private static DefaultHttpContext Request(string method = "GET", string path = "/things", bool credential = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        if (credential)
        {
            context.Request.Headers.Authorization = "Bearer " + Sentinel;
            context.Request.Headers["X-Api-Key"] = Sentinel;
            context.Request.QueryString = new QueryString("?access_token=" + Sentinel);
            context.Request.Headers.Cookie = "session=" + Sentinel;
        }

        return context;
    }

    private static string Dump(object? value, int depth = 0)
    {
        if (value is null || depth > 5) return "";
        if (value is string text) return text;
        if (value is IEnumerable items) return string.Join('|', items.Cast<object?>().Select(i => Dump(i, depth + 1)));
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("Neemle", StringComparison.Ordinal) != true)
        {
            return value.ToString() ?? "";
        }

        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var parts = type.GetFields(all).Select(f => Dump(f.GetValue(value), depth + 1))
            .Concat(type.GetProperties(all).Where(p => p.GetIndexParameters().Length == 0).Select(p => Dump(p.GetValue(value), depth + 1)));
        return value + "|" + string.Join('|', parts);
    }

    [Fact(DisplayName = "[UC-029] a provider with no script answers Anonymous, counts the call and names itself")]
    public async Task An_empty_script_is_anonymous()
    {
        var fake = new FakeAuthenticationProvider("a");

        var result = await fake.AuthenticateAsync(Request(), CancellationToken.None);

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Equal(1, fake.Calls);
        Assert.Equal("a", fake.Name);
        Assert.Equal("fake", fake.Descriptor.Name);
        Assert.Equal("FakeAuthenticationProvider a: 1 call(s)", fake.ToString());
    }

    [Fact(DisplayName = "[UC-029] the script gives Anonymous, Authenticated, Challenge and Failed in order, then repeats the last step")]
    public async Task The_script_runs_in_order_and_repeats_the_last()
    {
        var challenge = new AuthChallenge("Bearer");
        var fake = new FakeAuthenticationProvider(
            "a", FakeAuthStep.Anonymous(), FakeAuthStep.Authenticated(Caller), FakeAuthStep.Challenge(challenge), FakeAuthStep.Failed());

        var results = new List<AuthResult>();
        for (var i = 0; i < 5; i++) results.Add(await fake.AuthenticateAsync(Request(), CancellationToken.None));

        Assert.Equal(
            [AuthResultKind.Anonymous, AuthResultKind.Authenticated, AuthResultKind.Challenge, AuthResultKind.Failed, AuthResultKind.Failed],
            results.Select(r => r.Kind));
        Assert.Same(Caller, results[1].Principal);
        Assert.Same(challenge, results[2].ChallengeToSend);
        Assert.Equal(5, fake.Calls);
    }

    [Fact(DisplayName = "[UC-029] a Throw step throws from the call and a Fault step returns a faulted task, each counted")]
    public async Task Throw_and_fault_are_scripted()
    {
        var fake = new FakeAuthenticationProvider(
            "a", FakeAuthStep.Throw(new InvalidOperationException("boom")), FakeAuthStep.Fault(new TimeoutException("late")));

        Assert.Throws<InvalidOperationException>(() => { _ = fake.AuthenticateAsync(Request(), CancellationToken.None); });
        await Assert.ThrowsAsync<TimeoutException>(() => fake.AuthenticateAsync(Request(), CancellationToken.None));
        Assert.Equal(2, fake.Calls);
    }

    [Fact(DisplayName = "[UC-029] an Await step stays pending until its source completes, then yields the source's result")]
    public async Task Await_waits_for_the_source()
    {
        var source = new TaskCompletionSource<AuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeAuthenticationProvider("a", FakeAuthStep.Await(source));

        var call = fake.AuthenticateAsync(Request(), CancellationToken.None);
        await Task.Yield();
        Assert.False(call.IsCompleted);

        source.SetResult(AuthResult.Authenticated(Caller));

        Assert.Same(Caller, (await call).Principal);
    }

    [Fact(DisplayName = "[UC-029] an Await step is cancelled by the token it was given")]
    public async Task Await_is_cancelled_by_the_token()
    {
        var source = new TaskCompletionSource<AuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeAuthenticationProvider("a", FakeAuthStep.Await(source));
        using var cancellation = new CancellationTokenSource();

        var call = fake.AuthenticateAsync(Request(), cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    [Fact(DisplayName = "[UC-029] the provider records the method, the path and whether an Authorization header was present, per call, in order")]
    public async Task Requests_are_recorded()
    {
        var fake = new FakeAuthenticationProvider("a");

        await fake.AuthenticateAsync(Request("GET", "/one"), CancellationToken.None);
        await fake.AuthenticateAsync(Request("POST", "/two", credential: true), CancellationToken.None);
        await fake.AuthenticateAsync(new DefaultHttpContext(), CancellationToken.None);

        Assert.Equal(
            [new FakeAuthRequest("GET", "/one", false), new FakeAuthRequest("POST", "/two", true), new FakeAuthRequest("", "", false)],
            fake.Seen);
    }

    [Fact(DisplayName = "[UC-029] steps and arguments are checked: a null context, principal, challenge, exception or source is refused")]
    public async Task Arguments_are_checked()
    {
        var fake = new FakeAuthenticationProvider("a");

        await Assert.ThrowsAsync<ArgumentNullException>(() => fake.AuthenticateAsync(null!, CancellationToken.None));
        Assert.Throws<ArgumentNullException>(() => FakeAuthStep.Authenticated(null!));
        Assert.Throws<ArgumentNullException>(() => FakeAuthStep.Challenge(null!));
        Assert.Throws<ArgumentNullException>(() => FakeAuthStep.Throw(null!));
        Assert.Throws<ArgumentNullException>(() => FakeAuthStep.Fault(null!));
        Assert.Throws<ArgumentNullException>(() => FakeAuthStep.Await(null!));
    }

    [Fact(DisplayName = "[SEC][UC-033] a sentinel credential sent through the fake in a header, a query, a key header and a cookie appears nowhere in its recorded state or its text")]
    public async Task The_credential_is_never_recorded()
    {
        var source = new TaskCompletionSource<AuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeAuthenticationProvider(
            "a", FakeAuthStep.Anonymous(), FakeAuthStep.Authenticated(Caller), FakeAuthStep.Challenge(new AuthChallenge("Bearer")),
            FakeAuthStep.Failed(), FakeAuthStep.Throw(new InvalidOperationException("rejected")),
            FakeAuthStep.Fault(new TimeoutException("late")), FakeAuthStep.Await(source));
        var thrown = new List<string>();

        for (var i = 0; i < 6; i++)
        {
            try { await fake.AuthenticateAsync(Request(credential: true), CancellationToken.None); }
            catch (Exception exception) { thrown.Add(exception.ToString()); }
        }

        source.SetResult(AuthResult.Failed());
        await fake.AuthenticateAsync(Request(credential: true), CancellationToken.None);

        Assert.Equal(7, fake.Calls);
        Assert.Equal(7, fake.Seen.Count);
        Assert.DoesNotContain(Sentinel, Dump(fake), StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, fake.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, string.Join('|', fake.Seen.Select(r => r.ToString())), StringComparison.Ordinal);
        Assert.All(thrown, text => Assert.DoesNotContain(Sentinel, text, StringComparison.Ordinal));
        Assert.Equal(2, thrown.Count);
        Assert.All(fake.Seen, request => Assert.True(request.CarriedAuthorization));
    }
}
