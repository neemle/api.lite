namespace Neemle.ApiLite;

public readonly record struct McpToolArgumentSpec(
    string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
    IReadOnlyList<string>? SatisfiedBy = null, bool GroupRequired = false, string? Schema = null,
    bool AllowsStringArrayValues = false, bool AllowsObjectValues = false, bool RequiredByTool = false)
{
}
