using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal sealed class ServedIndex
{
    internal sealed record Relation(ServedCall Call, bool Behind);

    private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _deriving;
    private readonly Dictionary<ISymbol, List<IMethodSymbol>> _overriding = new(SymbolEqualityComparer.Default);

    private readonly Dictionary<ISymbol, IReadOnlyList<(IMethodSymbol Method, bool Behind)>> _linked =
        new(SymbolEqualityComparer.Default);

    private readonly Dictionary<INamedTypeSymbol, ILookup<ISymbol, IMethodSymbol>> _implemented =
        new(SymbolEqualityComparer.Default);

    private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<INamedTypeSymbol>> _around =
        new(SymbolEqualityComparer.Default);

    private readonly ILookup<ISymbol?, ServedCall> _serving;
    private readonly ILookup<ISymbol?, ServedCall> _servedIn;
    private readonly ILookup<string, ServedCall> _named;
    private readonly ILookup<ISymbol?, Relation> _related;

    internal ServedIndex(Compilation compilation, IReadOnlyList<ServedCall> calls)
    {
        var types = Reaching(compilation, calls)
            .SelectMany(a => RemovedAuthorizerMember.Types(a.GlobalNamespace))
            .ToList();
        _deriving = Derivations(types);
        foreach (var method in types.SelectMany(t => t.GetMembers().OfType<IMethodSymbol>())) Overriding(method);
        _serving = calls.ToLookup(c => c.Method.OriginalDefinition, SymbolEqualityComparer.Default);
        _servedIn = calls.ToLookup(c => c.Method.ContainingType.OriginalDefinition, SymbolEqualityComparer.Default);
        _named = calls.ToLookup(c => c.Method.Name, StringComparer.Ordinal);
        _related = calls
            .SelectMany(c => Linked(c.Method).Select(l => (l.Method, Relation: new Relation(c, l.Behind))))
            .ToLookup(x => x.Method.OriginalDefinition, x => x.Relation, SymbolEqualityComparer.Default);
    }

    internal IReadOnlyList<ServedCall> Of(IMethodSymbol method) => [.. _serving[method.OriginalDefinition]];

    internal IReadOnlyList<Relation> Around(IMethodSymbol method) => [.. _related[method.OriginalDefinition]];

    internal bool ReplacedByNew(IMethodSymbol method) =>
        (method.IsVirtual || method.IsOverride) && _named[method.Name].Any(c =>
            DeclaredNew(c.Method) && SameParameters(c.Method, method)
            && Below(c.Method.ContainingType, method.ContainingType));

    private static bool DeclaredNew(IMethodSymbol method) => method.DeclaringSyntaxReferences
        .Select(r => r.GetSyntax())
        .OfType<MethodDeclarationSyntax>()
        .Any(m => m.Modifiers.Any(SyntaxKind.NewKeyword));

    private static bool SameParameters(IMethodSymbol left, IMethodSymbol right) =>
        left.Parameters.Select(p => p.Type)
            .SequenceEqual(right.Parameters.Select(p => p.Type), SymbolEqualityComparer.Default);

    private static bool Below(INamedTypeSymbol type, INamedTypeSymbol above)
    {
        for (var at = type.BaseType; at is not null; at = at.BaseType)
            if (Same(at, above))
                return true;
        return false;
    }

    internal bool Reads(INamedTypeSymbol type) => Declares(type) || Deriving(type).Any(Declares);

    internal bool Declares(INamedTypeSymbol type) => _servedIn[type.OriginalDefinition].Any();

    internal IEnumerable<ServedCall> InheritedBy(INamedTypeSymbol type)
    {
        for (var at = type.BaseType; at is not null; at = at.BaseType)
            foreach (var call in _servedIn[at.OriginalDefinition])
                if (!Below(call.Method).Any(m => Same(m.ContainingType, type) && Of(m).Count > 0))
                    yield return call;
    }

    internal IReadOnlyList<(IMethodSymbol Method, bool Behind)> Linked(IMethodSymbol method)
    {
        if (_linked.TryGetValue(method, out var found)) return found;
        var chain = new List<IMethodSymbol>();
        for (var at = method; at is not null; at = at.OverriddenMethod) chain.Add(at);
        var below = Below(method);
        var run = chain.Concat(below).Select(m => m.OriginalDefinition).ToList();
        var contracts = new[] { method.ContainingType }.Concat(Deriving(method.ContainingType))
            .SelectMany(t => Implemented(t, run))
            .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default);
        return _linked[method] =
            [.. chain.Skip(1).Concat(contracts).Select(m => (m, true)), .. below.Select(m => (m, false))];
    }

    internal IReadOnlyList<INamedTypeSymbol> TypesAround(INamedTypeSymbol type)
    {
        if (_around.TryGetValue(type, out var found)) return found;
        var classes = new List<INamedTypeSymbol>(Deriving(type));
        for (var at = type; at is not null; at = at.BaseType) classes.Add(at);
        return _around[type] = classes.Concat(classes.SelectMany(t => t.AllInterfaces))
            .Select(t => t.OriginalDefinition)
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .ToList();
    }

    private static bool Same(ISymbol left, ISymbol right) =>
        SymbolEqualityComparer.Default.Equals(left.OriginalDefinition, right.OriginalDefinition);

    private IReadOnlyList<INamedTypeSymbol> Deriving(INamedTypeSymbol type) =>
        _deriving.TryGetValue(type.OriginalDefinition, out var found) ? found : [];

    private IReadOnlyList<IMethodSymbol> Below(IMethodSymbol method) =>
        _overriding.TryGetValue(method.OriginalDefinition, out var found) ? found : [];

    private void Overriding(IMethodSymbol method)
    {
        for (var at = method.OverriddenMethod; at is not null; at = at.OverriddenMethod)
        {
            if (!_overriding.TryGetValue(at.OriginalDefinition, out var found))
                _overriding[at.OriginalDefinition] = found = [];
            found.Add(method);
        }
    }

    private IEnumerable<IMethodSymbol> Implemented(INamedTypeSymbol type, IReadOnlyList<IMethodSymbol> run)
    {
        if (type.AllInterfaces.IsEmpty) return [];
        if (!_implemented.TryGetValue(type, out var map))
            _implemented[type] = map = type.AllInterfaces
                .SelectMany(contract => contract.GetMembers().OfType<IMethodSymbol>())
                .Select(member => (Member: member, By: type.FindImplementationForInterfaceMember(member)))
                .Where(x => x.By is not null)
                .ToLookup(x => x.By!.OriginalDefinition, x => x.Member, SymbolEqualityComparer.Default);
        return run.SelectMany(m => map[m]);
    }

    private static Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> Derivations(List<INamedTypeSymbol> types)
    {
        var index = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
        foreach (var type in types)
            for (var at = type.BaseType; at is not null; at = at.BaseType)
            {
                if (!index.TryGetValue(at.OriginalDefinition, out var found))
                    index[at.OriginalDefinition] = found = [];
                found.Add(type);
            }

        return index;
    }

    private static IEnumerable<IAssemblySymbol> Reaching(Compilation compilation, IReadOnlyList<ServedCall> calls)
    {
        var pool = new[] { compilation.Assembly }
            .Concat(compilation.SourceModule.ReferencedAssemblySymbols)
            .ToList();
        var reached = new HashSet<string>(
            calls.Select(c => c.Method.ContainingAssembly.Name), StringComparer.Ordinal);
        while (pool.Where(a => !reached.Contains(a.Name) && RefersTo(a, reached)).ToList() is { Count: > 0 } more)
            reached.UnionWith(more.Select(a => a.Name));
        return pool.Where(a => reached.Contains(a.Name));
    }

    private static bool RefersTo(IAssemblySymbol assembly, HashSet<string> names) =>
        assembly.Modules.SelectMany(m => m.ReferencedAssemblies).Any(r => names.Contains(r.Name));
}
