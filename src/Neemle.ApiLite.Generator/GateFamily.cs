using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class GateFamily
{
    private readonly Dictionary<IAssemblySymbol, ImmutableHashSet<INamedTypeSymbol>> _declared =
        new(SymbolEqualityComparer.Default);

    private readonly Dictionary<INamedTypeSymbol, string> _declarers = new(SymbolEqualityComparer.Default);

    internal GateFamily(Compilation compilation, IReadOnlyList<IAssemblySymbol> referenced)
    {
        Own = DeclaredBy(compilation.Assembly);
        foreach (var assembly in referenced.OrderBy(a => a.Name, StringComparer.Ordinal))
        foreach (var gate in DeclaredBy(assembly))
            if (!_declarers.ContainsKey(gate)) _declarers[gate] = assembly.Name;
        All = Own.Union(_declarers.Keys);
    }

    internal ImmutableHashSet<INamedTypeSymbol> Own { get; }

    internal ImmutableHashSet<INamedTypeSymbol> All { get; }

    internal string Declarer(INamedTypeSymbol type) =>
        _declarers.TryGetValue(type.OriginalDefinition, out var assembly) ? assembly : "";

    internal string Model(INamedTypeSymbol type) => _declared.Keys
        .OrderBy(a => a.Name, StringComparer.Ordinal)
        .SelectMany(a => a.GetAttributes())
        .Where(a => a.ClassName() == DeclarationAttributes.Gate
            && SymbolEqualityComparer.Default.Equals(a.TypeArg(0), type.OriginalDefinition))
        .Select(a => $"{a.NamedArguments.FirstOrDefault(n => n.Key == "Model").Value.Value}")
        .First();

    internal ImmutableHashSet<INamedTypeSymbol> DeclaredBy(IAssemblySymbol assembly)
    {
        if (!_declared.TryGetValue(assembly, out var gates))
            _declared[assembly] = gates = assembly.GetAttributes()
                .Where(a => a.ClassName() == DeclarationAttributes.Gate)
                .Select(a => a.TypeArg(0))
                .OfType<INamedTypeSymbol>()
                .Select(t => t.OriginalDefinition)
                .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        return gates;
    }

    internal INamedTypeSymbol? Match(INamedTypeSymbol type)
    {
        for (var at = type; at is not null; at = at.BaseType)
            if (All.Contains(at.OriginalDefinition))
                return at;
        return null;
    }
}
