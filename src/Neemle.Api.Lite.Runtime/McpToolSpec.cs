namespace Neemle.Api.Lite;

public readonly record struct McpToolSpec(string Name, string Description, IReadOnlyList<McpToolArgumentSpec> Args);
