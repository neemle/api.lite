using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class GateFamily
{
    internal readonly record struct Gate(string Name, string Assembly)
    {
        internal static Gate Of(INamedTypeSymbol type) => new(
            SymbolNames.MetadataName(type.OriginalDefinition), type.OriginalDefinition.ContainingAssembly?.Name ?? "");
    }

    private readonly Dictionary<IAssemblySymbol, ImmutableHashSet<Gate>> _declared =
        new(SymbolEqualityComparer.Default);

    private readonly Dictionary<Gate, string> _declarers = [];
    private readonly HashSet<Gate> _all = [];

    internal GateFamily(Compilation compilation, IReadOnlyList<IAssemblySymbol> referenced)
    {
        Own = DeclaredBy(compilation.Assembly);
        _all.UnionWith(Own);
        foreach (var assembly in referenced.OrderBy(a => a.Name, StringComparer.Ordinal))
        foreach (var gate in DeclaredBy(assembly))
        {
            _all.Add(gate);
            if (!_declarers.ContainsKey(gate)) _declarers[gate] = assembly.Name;
        }
    }

    internal ImmutableHashSet<Gate> Own { get; }

    internal ImmutableHashSet<Gate> All => _all.ToImmutableHashSet();

    internal string Declarer(INamedTypeSymbol type) =>
        _declarers.TryGetValue(Gate.Of(type), out var assembly) ? assembly : "";

    internal ImmutableHashSet<Gate> DeclaredBy(IAssemblySymbol assembly)
    {
        if (!_declared.TryGetValue(assembly, out var gates))
            _declared[assembly] = gates = assembly.GetAttributes()
                .Where(a => a.ClassName() == DeclarationAttributes.Gate)
                .Select(a => a.TypeArg(0))
                .OfType<INamedTypeSymbol>()
                .Select(Gate.Of)
                .ToImmutableHashSet();
        return gates;
    }

    internal INamedTypeSymbol? Match(INamedTypeSymbol type)
    {
        for (var at = type; at is not null; at = at.BaseType)
            if (_all.Contains(Gate.Of(at)))
                return at;
        return null;
    }
}
