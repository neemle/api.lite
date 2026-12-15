using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ToolArguments
{
    internal static IEnumerable<(string Path, string Name)> Of(IMethodSymbol tool)
    {
        var aliases = Aliases(tool);
        var found = tool.Parameters
            .Where(p => !IsSupplied(p))
            .SelectMany(p => Under(p.Name, p.Name, p.Type, new HashSet<ISymbol>(SymbolEqualityComparer.Default)))
            .ToList();
        return found.Concat(found.SelectMany(x => aliases[x.Path].Select(alias => (alias, alias))));
    }

    private static bool IsSupplied(IParameterSymbol parameter) =>
        ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentUserAttribute)
        || ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentPatAttribute)
        || ParameterRoles.IsRequestToken(parameter);

    private static IEnumerable<(string Path, string Name)> Under(
        string path, string name, ITypeSymbol type, HashSet<ISymbol> walking)
    {
        yield return (path, name);
        var shape = McpToolGenerator.ShapeSetElement(type) ?? Shape(type);
        if (shape is null || !walking.Add(shape)) yield break;
        foreach (var member in McpToolGenerator.Positional(shape))
        foreach (var argument in Under(path + "." + member.Name, member.Name, member.Type, walking))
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
