namespace Neemle.Api.Lite;

public readonly struct Clearable<T> where T : struct
{
    private Clearable(ClearableState state, T? value)
    {
        State = state;
        Value = value;
    }

    public ClearableState State { get; }

    public T? Value { get; }

    public bool IsUnchanged => State == ClearableState.Unchanged;

    public bool IsCleared => State == ClearableState.Cleared;

    public bool IsSet => State == ClearableState.Set;

    public static Clearable<T> Unchanged => default;

    public static Clearable<T> Cleared => new(ClearableState.Cleared, null);

    public static Clearable<T> Of(T value) => new(ClearableState.Set, value);
}
