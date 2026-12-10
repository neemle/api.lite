using Microsoft.AspNetCore.Http;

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

    // Waits for the source and nothing else: it never looks at its token.
    internal static ScriptedProvider Deaf(TaskCompletionSource<AuthResult?> source, string name = "deaf") =>
        new(name, _ => source.Task);
}

internal static class Settle
{
    // Lets the work that is ready run, without a clock: the test thread yields up to the bound and then reports.
    internal static async Task<bool> Until(Func<bool> condition)
    {
        for (var i = 0; i < 20000 && !condition(); i++) await Task.Yield();
        return condition();
    }
}
