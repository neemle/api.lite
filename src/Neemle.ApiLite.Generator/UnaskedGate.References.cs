using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private const string Controller = "Neemle.ApiLite.ApiControllerAttribute";

    internal sealed record Call(IMethodSymbol Method, bool Rest, ImmutableHashSet<string> Declared);

    private sealed record Relation(Call Call, bool Behind);

    internal static IReadOnlyList<Call> Calls(Compilation compilation, ModelDeclarations declarations)
    {
        var declared = declarations.Gates.Select(g => g.Attribute).ToImmutableHashSet(StringComparer.Ordinal);
        var hosts = RemovedAuthorizerMember.Types(compilation.Assembly.GlobalNamespace)
            .Any(t => ApiGenerator.HasAttr(t, McpToolGenerator.HostAttribute));
        var tools = McpToolGenerator.Actions(compilation)
            .Where(m => hosts || IsOwn(compilation, m))
            .Select(m => new Call(m, false, declared));
        var theirs = McpToolGenerator.Scanned(compilation)
            .Where(a => !IsOwn(compilation, a))
            .SelectMany(a => Actions(a, DeclaredBy(a)));
        return [.. Actions(compilation.Assembly, declared), .. tools, .. theirs];
    }

    private static IEnumerable<Call> Actions(IAssemblySymbol assembly, ImmutableHashSet<string> declared) =>
        RemovedAuthorizerMember.Types(assembly.GlobalNamespace)
            .Where(t => ApiGenerator.HasAttr(t, Controller))
            .SelectMany(ApiGenerator.VerbActions)
            .Select(x => new Call(x.Method, true, declared));

    private static ImmutableHashSet<string> DeclaredBy(IAssemblySymbol assembly) =>
        assembly.GetAttributes()
            .Where(a => a.ClassName() == DeclarationAttributes.Gate)
            .Select(a => a.TypeArg(0))
            .OfType<INamedTypeSymbol>()
            .Select(SymbolNames.MetadataName)
            .ToImmutableHashSet(StringComparer.Ordinal);

    private static bool Overrides(IMethodSymbol method, IMethodSymbol overridden)
    {
        for (var at = method.OverriddenMethod; at is not null; at = at.OverriddenMethod)
            if (SymbolEqualityComparer.Default.Equals(at.OriginalDefinition, overridden.OriginalDefinition))
                return true;
        return false;
    }

    private sealed class Served
    {
        private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _deriving;
        private readonly ILookup<ISymbol?, Call> _serving;
        private readonly ILookup<ISymbol?, Relation> _around;

        internal Served(Compilation compilation, IReadOnlyList<Call> calls)
        {
            All = calls;
            _deriving = Derivations(compilation, calls);
            _serving = calls.ToLookup(c => c.Method.OriginalDefinition, SymbolEqualityComparer.Default);
            _around = calls
                .SelectMany(c => Linked(c.Method).Select(l => (l.Method, Relation: new Relation(c, l.Behind))))
                .ToLookup(x => x.Method.OriginalDefinition, x => x.Relation, SymbolEqualityComparer.Default);
        }

        internal IReadOnlyList<Call> All { get; }

        internal IReadOnlyList<Call> Of(IMethodSymbol method) => [.. _serving[method.OriginalDefinition]];

        internal IReadOnlyList<Relation> Around(IMethodSymbol method) => [.. _around[method.OriginalDefinition]];

        internal bool Inherits(INamedTypeSymbol type, IMethodSymbol method) =>
            Deriving(method.ContainingType).Contains(type, SymbolEqualityComparer.Default)
            && !type.GetMembers().OfType<IMethodSymbol>().Any(m => Overrides(m, method) && Of(m).Count > 0);

        private IReadOnlyList<INamedTypeSymbol> Deriving(INamedTypeSymbol type) =>
            _deriving.TryGetValue(type.OriginalDefinition, out var found) ? found : [];

        internal IReadOnlyList<INamedTypeSymbol> TypesAround(INamedTypeSymbol type)
        {
            var classes = new List<INamedTypeSymbol>(Deriving(type));
            for (var at = type; at is not null; at = at.BaseType) classes.Add(at);
            return classes.Concat(classes.SelectMany(t => t.AllInterfaces))
                .Select(t => t.OriginalDefinition)
                .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
                .ToList();
        }

        internal IReadOnlyList<(IMethodSymbol Method, bool Behind)> Linked(IMethodSymbol method)
        {
            var deriving = Deriving(method.ContainingType);
            var below = deriving.SelectMany(t => t.GetMembers().OfType<IMethodSymbol>())
                .Where(m => Overrides(m, method))
                .ToList();
            var chain = new List<IMethodSymbol>();
            for (var at = method; at is not null; at = at.OverriddenMethod) chain.Add(at);
            var run = new HashSet<ISymbol>(
                chain.Concat(below).Select(m => m.OriginalDefinition), SymbolEqualityComparer.Default);
            var contracts = new[] { method.ContainingType }.Concat(deriving)
                .SelectMany(t => Implemented(t, run))
                .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default);
            return [.. chain.Skip(1).Concat(contracts).Select(m => (m, true)), .. below.Select(m => (m, false))];
        }

        private static IEnumerable<IMethodSymbol> Implemented(INamedTypeSymbol type, HashSet<ISymbol> run) =>
            type.AllInterfaces
                .SelectMany(contract => contract.GetMembers().OfType<IMethodSymbol>())
                .Where(member => type.FindImplementationForInterfaceMember(member) is { } by
                    && run.Contains(by.OriginalDefinition));

        private static Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> Derivations(
            Compilation compilation, IReadOnlyList<Call> calls)
        {
            var index = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
            var types = Reaching(compilation, calls)
                .SelectMany(a => RemovedAuthorizerMember.Types(a.GlobalNamespace));
            foreach (var type in types)
                for (var at = type.BaseType; at is not null; at = at.BaseType)
                {
                    if (!index.TryGetValue(at.OriginalDefinition, out var found))
                        index[at.OriginalDefinition] = found = [];
                    found.Add(type);
                }

            return index;
        }

        private static IEnumerable<IAssemblySymbol> Reaching(Compilation compilation, IReadOnlyList<Call> calls)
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

    private sealed partial class Search
    {
        private void Walk(Call call)
        {
            var declarations = _served.Linked(call.Method).Select(l => l.Method).Prepend(call.Method);
            foreach (var declaration in declarations.Where(d => !IsOwn(_compilation, d)))
                Declaration(declaration, call);
            var type = call.Method.ContainingType;
            var types = _served.TypesAround(type);
            foreach (var around in types.Where(t => !IsOwn(_compilation, t)))
                Each(around.GetAttributes(), around, Place.Type, call);
            foreach (var ctor in type.InstanceConstructors.Where(c => !IsOwn(_compilation, c)))
                Each(ctor.GetAttributes(), ctor, Place.Other, call);
            var assemblies = types.Select(t => t.ContainingAssembly).OfType<IAssemblySymbol>()
                .Distinct<IAssemblySymbol>(SymbolEqualityComparer.Default);
            foreach (var assembly in assemblies.Where(a => !IsOwn(_compilation, a)))
                Manifest(assembly, call);
        }

        private void Manifest(IAssemblySymbol assembly, Call call)
        {
            Each(assembly.GetAttributes(), assembly, Place.Assembly, call);
            foreach (var module in assembly.Modules) Each(module.GetAttributes(), module, Place.Module, call);
        }

        private void Declaration(IMethodSymbol method, Call call)
        {
            Each(method.GetAttributes(), method, Place.Method, call);
            Each(method.GetReturnTypeAttributes(), method, Place.Signature, call);
            foreach (var parameter in method.Parameters)
                Each(parameter.GetAttributes(), parameter, Place.Signature, call);
        }

        private void Each(ImmutableArray<AttributeData> attributes, ISymbol target, Place place, Call call)
        {
            foreach (var attribute in attributes)
                Judge(new Use(attribute.AttributeClass!, target, place, attribute, null), call);
        }
    }
}
