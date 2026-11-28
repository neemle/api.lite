namespace Neemle.ApiLite;

public readonly record struct Outcome<T>
{
    public T? Value { get; }
    public OutcomeError? Error { get; }

    public bool IsOk => Error is null;

    // An OK outcome that created what it carries: a generated endpoint answers it 201 instead of 200, with the same body.
    public bool IsCreated { get; }

    // The status a generated endpoint answers an OK outcome with.
    public int OkStatusCode => IsCreated ? 201 : 200;

    private Outcome(T? value, OutcomeError? error, bool created = false)
    {
        Value = value;
        Error = error;
        IsCreated = created;
    }

    public static Outcome<T> Ok(T value) => new(value, null);
    public static Outcome<T> Created(T value) => new(value, null, true);
    public static Outcome<T> Fail(OutcomeError error) => new(default, error);

    public static Outcome<T> Invalid(string message) => Fail(OutcomeError.Validation(message));
    public static Outcome<T> Forbidden(string message) => Fail(OutcomeError.Forbidden(message));
    public static Outcome<T> NotFound(string message) => Fail(OutcomeError.NotFound(message));
    public static Outcome<T> Conflict(string message) => Fail(OutcomeError.Conflict(message));
}
