using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ToolArguments
{
    internal const int MaxEntries = 50_000;

    internal static IEnumerable<(string Path, string Name, string? Argument)> Of(IMethodSymbol tool)
    {
        var aliases = Aliases(tool);
        var found = tool.Parameters.Where(p => !IsSupplied(p)).SelectMany(p => Spelled(p, aliases))
            .Take(MaxEntries).ToList();
        return found.Concat(found.SelectMany(x => aliases[x.Path].Select(alias => (alias, alias, (string?)alias))));
    }

    private static IEnumerable<(string Path, string Name, string? Argument)> Spelled(
        IParameterSymbol parameter, ILookup<string, string> aliases)
    {
        var walking = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var bindsMembers = McpToolGenerator.ShapeSetElement(parameter.Type) is null;
        foreach (var (path, name) in Under(parameter.Name, parameter.Name, parameter.Type, walking, 0))
        {
            var depth = path.Count(c => c == '.');
            var argument = depth == 0 ? parameter.Name : depth == 1 && bindsMembers ? Casing.Camel(name) : null;
            yield return (path, name, argument is null ? null : aliases[path].FirstOrDefault() ?? argument);
        }
    }

    private static bool IsSupplied(IParameterSymbol parameter) =>
        ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentUserAttribute)
        || ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentPatAttribute)
        || ParameterRoles.IsRequestToken(parameter);

    private static IEnumerable<(string Path, string Name)> Under(
        string path, string name, ITypeSymbol type, HashSet<ISymbol> walking, int depth)
    {
        yield return (path, name);
        var shape = depth < McpSchemaWalk.MaxDepth ? McpToolGenerator.ShapeSetElement(type) ?? Shape(type) : null;
        if (shape is null || !walking.Add(shape)) yield break;
        foreach (var member in McpToolGenerator.Positional(shape))
        foreach (var argument in Under(path + "." + member.Name, member.Name, member.Type, walking, depth + 1))
            yield return argument;
        walking.Remove(shape);
    }

    private static INamedTypeSymbol? Shape(ITypeSymbol type) =>
        Present(type) is INamedTypeSymbol named && !IsFramework(named.ContainingNamespace.ToDisplayString())
            ? named
            : null;

    private static ITypeSymbol Present(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : type;

    private static bool IsFramework(string space) =>
        space == "System" || space.StartsWith("System.", StringComparison.Ordinal);

    private static ILookup<string, string> Aliases(IMethodSymbol tool) => tool.GetAttributes()
        .Where(a => a.ClassName() == McpToolGenerator.ToolAttribute)
        .SelectMany(a => a.NamedArguments.Where(n => n.Key == "Arguments" && !n.Value.IsNull))
        .SelectMany(n => n.Value.Values)
        .Select(v => $"{v.Value}".Split(['='], 2))
        .Where(split => split.Length == 2)
        .SelectMany(split => split[1].Split('|').Select(alias => (Slot: split[0].Trim(), Alias: alias.Trim())))
        .ToLookup(x => x.Slot, x => x.Alias, StringComparer.Ordinal);
}
