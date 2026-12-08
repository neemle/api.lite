namespace Neemle.ApiLite;

// One entry of the registry overlay. A tool ADDED at run time carries all four parts (a spec, optionally an output
// schema, the access it declares and its handler). A spec REPLACING a generated tool carries only the spec and the
// output schema: its gates and its handler stay the host's own, so Security and Handler must be null there.
public sealed record McpRuntimeTool(
    McpToolSpec Spec, string? OutputSchema, McpToolSecurity? Security, Func<McpToolInvocation, Task<string>>? Handler);
