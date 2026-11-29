namespace Neemle.ApiLite;

// A member of an [McpEnvelope] whose outputSchema node is the [McpSchemaFragment] declared on it, and whose value is
// written by the codec of T. It is for a value the schema states more loosely than T would derive, such as an object
// whose keys depend on the request: the schema stays the declared one while the value stays typed.
public sealed class McpFragmentValue<T>
{
    private readonly T value;

    public McpFragmentValue(T value) => this.value = value;

    public T Get() => value;
}

public static class McpFragmentValue
{
    public static McpFragmentValue<T> Of<T>(T value) => new(value);
}
