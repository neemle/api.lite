namespace Neemle.ApiLite;

// A body member that remembers whether the request carried it: absent stays default (IsPresent false), a JSON null is
// present with a null value, and any other value is present with that value. Written as its value, or null; a member
// carrying [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] is left out while it is Absent.
public readonly record struct Optional<T>(bool IsPresent, T? Value)
{
    public static Optional<T> Absent => default;

    public static Optional<T> Of(T? value) => new(true, value);
}
