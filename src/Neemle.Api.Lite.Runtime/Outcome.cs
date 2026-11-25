namespace Neemle.Api.Lite;

public readonly record struct Outcome<T>
{
    public T? Value { get; }
    public OutcomeError? Error { get; }

    public bool IsOk => Error is null;

    private Outcome(T? value, OutcomeError? error)
    {
        Value = value;
        Error = error;
    }

    public static Outcome<T> Ok(T value) => new(value, null);
    public static Outcome<T> Fail(OutcomeError error) => new(default, error);

    public static Outcome<T> Invalid(string message) => Fail(OutcomeError.Validation(message));
    public static Outcome<T> Forbidden(string message) => Fail(OutcomeError.Forbidden(message));
    public static Outcome<T> NotFound(string message) => Fail(OutcomeError.NotFound(message));
    public static Outcome<T> Conflict(string message) => Fail(OutcomeError.Conflict(message));
}
