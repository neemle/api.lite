using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

// A provider whose answer the test scripts completely: what the shared fake cannot say (an answer of an undefined kind,
// no answer at all, a wait that ignores the token it was given).
internal sealed class ScriptedProvider(string name, Func<CancellationToken, Task<AuthResult?>> script) : IAuthenticationProvider
{
    private int calls;

    public string Name { get; } = name;

    public AuthSchemeDescriptor Descriptor { get; } = new("scripted", OpenApiSecuritySchemeObject.Http("bearer"));

    public int Calls => Volatile.Read(ref calls);

    public async Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        return (await script(cancellationToken))!;
    }

    internal static ScriptedProvider Undefined(string name = "undefined") =>
        new(name, _ => Task.FromResult<AuthResult?>(AuthResult.OfUndefinedKind(99)));

    internal static ScriptedProvider NoAnswer(string name = "null") => new(name, _ => Task.FromResult<AuthResult?>(null));

    internal static IAuthenticationProvider Failing(string how) => how switch
    {
        "throws" => Scripted(FakeAuthStep.Throw(new InvalidOperationException("boom"))),
        "faults" => Scripted(FakeAuthStep.Fault(new InvalidOperationException("boom"))),
        "failed" => Scripted(FakeAuthStep.Failed()),
        "undefined kind" => Undefined(),
        _ => NoAnswer(),
    };

    private static FakeAuthenticationProvider Scripted(FakeAuthStep step) => new("a", step);

    // Waits for the source and nothing else: it never looks at its token.
    internal static ScriptedProvider Deaf(TaskCompletionSource<AuthResult?> source, string name = "deaf") =>
        new(name, _ => source.Task);
}

internal static class Settle
{
    // Waits, without a clock, for work that is bound to happen: the test that calls it carries the per-test timeout as
    // the failure detector.
    internal static async Task Until(Func<bool> condition)
    {
        while (!condition()) await Task.Yield();
    }

    // Lets the work that is ready run and reports whether the condition came true: the check that something did NOT
    // happen, which cannot be a wait.
    internal static async Task<bool> Becomes(Func<bool> condition)
    {
        for (var i = 0; i < 5000 && !condition(); i++) await Task.Yield();
        return condition();
    }
}
