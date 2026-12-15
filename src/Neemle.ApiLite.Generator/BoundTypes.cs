using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class BoundTypes
{
    private readonly Dictionary<ISymbol, List<ITypeSymbol>> _holders = new(SymbolEqualityComparer.Default);
    private readonly ILookup<ISymbol?, ServedCall> _arguments;

    internal BoundTypes(AccessScope scope, CancellationToken cancellation)
    {
        var arguments = scope.Calls
            .SelectMany(c => c.Method.Parameters.Where(p => !IsSupplied(p)).Select(p => (p.Type, Call: c)))
            .ToList();
        _arguments = arguments.ToLookup(x => (ISymbol?)x.Type, x => x.Call, SymbolEqualityComparer.Default);
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<ITypeSymbol>(arguments.Select(x => x.Type).Where(t => seen.Add(t)));
        while (queue.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var holder = queue.Dequeue();
            foreach (var held in Held(scope, holder))
            {
                if (!_holders.TryGetValue(held, out var holders)) _holders[held] = holders = [];
                holders.Add(holder);
                if (seen.Add(held)) queue.Enqueue(held);
            }
        }
    }

    internal List<INamedTypeSymbol> Definitions { get; } = [];

    internal IReadOnlyList<ServedCall> Binding(INamedTypeSymbol definition)
    {
        var calls = new List<ServedCall>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { definition };
        var queue = new Queue<ISymbol>();
        queue.Enqueue(definition);
        while (queue.Count > 0)
        {
            var held = queue.Dequeue();
            calls.AddRange(_arguments[held]);
            if (!_holders.TryGetValue(held, out var holders)) continue;
            foreach (var holder in holders)
                if (seen.Add(holder))
                    queue.Enqueue(holder);
        }

        return calls;
    }

    private static bool IsSupplied(IParameterSymbol parameter) =>
        ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentUserAttribute)
        || ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentPatAttribute);

    private IEnumerable<ITypeSymbol> Held(AccessScope scope, ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array) return [array.ElementType];
        if (type is not INamedTypeSymbol named) return [];
        var definition = named.OriginalDefinition;
        if (!SymbolEqualityComparer.Default.Equals(named, definition))
            return named.TypeArguments.Append(definition);
        if (!scope.IsOwn(definition)
            && !scope.Referenced.Contains(definition.ContainingAssembly, SymbolEqualityComparer.Default))
            return [];
        Definitions.Add(definition);
        return definition.InstanceConstructors.SelectMany(c => c.Parameters).Select(p => p.Type)
            .Concat(Properties(definition).Select(p => p.Type))
            .Concat(definition.AllInterfaces)
            .Concat(definition.BaseType is { } below ? [below] : System.Array.Empty<ITypeSymbol>());
    }

    internal static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type) =>
        type.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic);
}
