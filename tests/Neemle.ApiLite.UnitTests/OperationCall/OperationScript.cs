namespace Neemle.ApiLite.Tests;

// APIL-237: what the controllers of the operation call fixtures do for one test, and what they saw. The fixtures are
// compiled against this assembly; a static hook of theirs reaches the test's script through Current.
public sealed class OperationScript
{
    private static readonly AsyncLocal<OperationScript?> Held = new();

    public static OperationScript Current
    {
        get => Held.Value!;
        set => Held.Value = value;
    }

    // "enter <user>", "controller", "action" and "exit", in the order they happened.
    public List<string> Log { get; } = [];

    // The token the action was handed, and the second one of an action that takes two.
    public CancellationToken Token { get; set; }

    public CancellationToken Second { get; set; }

    // The failure the action answers with, or none for a success.
    public OutcomeError? Error { get; set; }

    public Exception? Thrown { get; set; }

    // The host's actor scope, as ApiLiteActorEnter names it.
    public static IDisposable Enter(Guid user)
    {
        Current.Log.Add("enter " + user);
        return new Exit(Current);
    }

    public Task<Outcome<T>> Answer<T>(T value)
    {
        Log.Add("action");
        if (Thrown is not null) return Task.FromException<Outcome<T>>(Thrown);
        return Task.FromResult(Error is { } error ? Outcome<T>.Fail(error) : Outcome<T>.Ok(value));
    }

    private sealed class Exit(OperationScript script) : IDisposable
    {
        public void Dispose() => script.Log.Add("exit");
    }
}
