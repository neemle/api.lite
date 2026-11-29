namespace Neemle.ApiLite;

// When a member of a type written at the API boundary is left out of its JSON object. Read by the codecs the generator
// emits and by the outputSchema of an [McpEnvelope]: a member left out under a condition is not required there, and one
// left out always is not described at all. The values and names are those of System.Text.Json's JsonIgnoreCondition.
public enum WireIgnoreCondition
{
    Never = 0,
    Always = 1,
    WhenWritingDefault = 2,
    WhenWritingNull = 3,
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class WireIgnoreAttribute : Attribute
{
    // Left unset, the member is never written.
    public WireIgnoreCondition Condition { get; set; } = WireIgnoreCondition.Always;
}
