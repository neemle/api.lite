namespace Neemle.ApiLite.Tests;

public sealed class OperationScript
{
    private static readonly AsyncLocal<OperationScript?> Held = new();

    public static OperationScript Current
    {
        get => Held.Value!;
        set => Held.Value = value;
    }

    public List<string> Log { get; } = [];

    public CancellationToken Token { get; set; }

    public CancellationToken SecondToken { get; set; }

    public OutcomeError? Error { get; set; }

    public Exception? Thrown { get; set; }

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
