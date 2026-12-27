using System.Text.Json;
using static Neemle.ApiLite.McpArgumentValidation;

namespace Neemle.ApiLite;

public sealed class McpToolIndex
{
    public McpToolIndex(IReadOnlyList<McpToolSpec> tools)
    {
        Tools = tools;
        Declared = tools.ToDictionary(
            t => t.Name,
            t => (IReadOnlyCollection<string>)new HashSet<string>(t.Args.Select(x => x.Name), StringComparer.Ordinal),
            StringComparer.Ordinal);
        Vocabulary = [.. tools.SelectMany(t => t.Args).Select(x => x.Name).Distinct(StringComparer.Ordinal)];
        Required = Arguments(tools, x => x.Required);
        RequiredGroups = Arguments(tools, x => x.GroupRequired);
        spelled = Arguments(tools, x => x.SatisfiedBy is { Count: > 0 });
        Contracts = tools.ToDictionary(t => t.Name, McpArgumentValidation.Contracts, StringComparer.Ordinal);
    }

    private readonly IReadOnlyDictionary<string, IReadOnlyList<McpRequiredArgument>> spelled;

    public IReadOnlyList<McpToolSpec> Tools { get; }

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Declared { get; }

    public IReadOnlyCollection<string> Vocabulary { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<McpRequiredArgument>> Required { get; }

    public IReadOnlyDictionary<string, IReadOnlyList<McpRequiredArgument>> RequiredGroups { get; }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, McpArgumentContract>> Contracts { get; }

    public string? ValidateShape(string toolName, JsonElement arguments) =>
        NotAnObject(toolName, arguments.ValueKind) ?? ValidateMembers(toolName, arguments);

    private static string? NotAnObject(string toolName, JsonValueKind kind)
    {
        if (kind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var sent = McpArgs.WireKind(kind);
        return $"Tool '{toolName}': 'arguments' must be a JSON object; got {Article(sent)} {sent}. Nothing was run.";
    }

    private string? ValidateMembers(string toolName, JsonElement arguments)
    {
        if (ValidateNoDuplicates(toolName, McpArgs.ArgumentNames(arguments)) is { } duplicate) return duplicate;
        if (Declared.TryGetValue(toolName, out var declared)
            && Validate(toolName, declared, McpArgs.ArgumentNames(arguments)) is { } unknown) return unknown;
        if (Contracts.TryGetValue(toolName, out var contracts)
            && ValidateKinds(toolName, contracts, McpArgs.ArgumentKinds(arguments)) is { } kind) return kind;
        if (Required.TryGetValue(toolName, out var required)
            && ValidateRequired(toolName, required, McpArgs.ArgumentKinds(arguments)) is { } missing) return missing;
        if (RequiredGroups.TryGetValue(toolName, out var groups)
            && ValidateRequiredGroup(toolName, groups, McpArgs.ArgumentKinds(arguments)) is { } group) return group;
        if (spelled.TryGetValue(toolName, out var aliased)
            && ValidateSpellings(toolName, aliased, arguments) is { } twice) return twice;
        return null;
    }

    public string? ValidateShape(string toolName, McpArguments arguments) => ValidateShape(toolName, arguments.Json);

    public string? ValidateValues(string toolName, McpArguments arguments) => ValidateValues(toolName, arguments.Json);

    public string? ValidateValues(string toolName, JsonElement arguments)
    {
        if (!Contracts.TryGetValue(toolName, out var contracts)) return null;
        return ValidateNumericArguments(toolName, contracts, arguments)
            ?? ValidateMapArguments(toolName, contracts, arguments);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<McpRequiredArgument>> Arguments(
        IReadOnlyList<McpToolSpec> tools, Func<McpToolArgumentSpec, bool> select) =>
        tools.Where(t => t.Args.Any(select)).ToDictionary(
            t => t.Name,
            t => (IReadOnlyList<McpRequiredArgument>)
                [.. t.Args.Where(select).Select(x => new McpRequiredArgument(x.Name, x.SatisfiedBy))],
            StringComparer.Ordinal);
}
