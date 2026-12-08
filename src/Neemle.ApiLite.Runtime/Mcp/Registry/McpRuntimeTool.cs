namespace Neemle.ApiLite;

// One entry of the registry overlay. A tool ADDED at run time carries all four parts (a spec, optionally an output
// schema, the access it declares and its handler). A spec REPLACING a generated tool carries only the spec and the
// output schema: its gates and its handler stay the host's own, so Security and Handler must be null there.
public sealed record McpRuntimeTool(
    McpToolSpec Spec, string? OutputSchema, McpToolSecurity? Security, Func<McpToolInvocation, Task<string>>? Handler)
{
    // The registry's own copy: the argument list and each argument's SatisfiedBy list are fresh arrays, so a host that
    // keeps a builder list and changes it after registering cannot change a tool that was validated and published.
    // (Null stays null: validation refuses a tool without an argument list.)
    internal McpRuntimeTool Owned() => this with
    {
        Spec = Spec with { Args = Spec.Args?.Select(OwnedArgument).ToArray()! },
    };

    private static McpToolArgumentSpec OwnedArgument(McpToolArgumentSpec argument) =>
        argument with { SatisfiedBy = argument.SatisfiedBy?.ToArray() };
}
