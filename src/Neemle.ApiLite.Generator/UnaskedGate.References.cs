using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private readonly HashSet<ISymbol> _read = new(SymbolEqualityComparer.Default);

        private void Walk(CancellationToken cancellation)
        {
            foreach (var call in scope.Calls)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var declaration in _served.Linked(call.Method).Select(l => l.Method).Prepend(call.Method))
                    if (Unread(declaration))
                        Declaration(declaration);
                Surroundings(call.Method.ContainingType);
            }

            foreach (var bound in Bound.Definitions.Where(d => !scope.IsOwn(d)))
                Members(bound);
        }

        private bool Unread(ISymbol symbol) => !scope.IsOwn(symbol) && _read.Add(symbol);

        private void Surroundings(INamedTypeSymbol type)
        {
            var types = _served.TypesAround(type);
            foreach (var around in types.Where(Unread))
                Each(around.GetAttributes(), around, Place.Type);
            foreach (var ctor in type.InstanceConstructors.Where(Unread)) Declaration(ctor);
            foreach (var assembly in types.Select(t => t.ContainingAssembly).OfType<IAssemblySymbol>())
                if (Unread(assembly))
                    Manifest(assembly);
        }

        private void Manifest(IAssemblySymbol assembly)
        {
            Each(assembly.GetAttributes(), assembly, Place.Assembly);
            foreach (var module in assembly.Modules) Each(module.GetAttributes(), module, Place.Module);
        }

        private void Declaration(IMethodSymbol method)
        {
            Each(method.GetAttributes(), method, Place.Method);
            Each(method.GetReturnTypeAttributes(), method, Place.Signature);
            Parameters(method);
        }

        private void Parameters(IMethodSymbol method)
        {
            foreach (var parameter in method.Parameters)
                Each(parameter.GetAttributes(), parameter, Place.Signature);
        }

        private void Members(INamedTypeSymbol type)
        {
            Each(type.GetAttributes(), type, Place.Type);
            foreach (var ctor in type.InstanceConstructors.Where(Unread)) Declaration(ctor);
            foreach (var property in BoundTypes.Properties(type).Where(Unread))
            {
                Each(property.GetAttributes(), property, Place.Other);
                foreach (var accessor in new[] { property.GetMethod, property.SetMethod }.OfType<IMethodSymbol>())
                    if (Unread(accessor))
                        Declaration(accessor);
            }
        }

        private void Each(ImmutableArray<AttributeData> attributes, ISymbol target, Place place)
        {
            foreach (var attribute in attributes)
                Judge(new Use(attribute.AttributeClass!, target, place, attribute, null));
        }
    }
}
