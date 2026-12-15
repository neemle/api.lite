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
        private readonly HashSet<ISymbol> _bodies = new(SymbolEqualityComparer.Default);

        private void Walk(CancellationToken cancellation)
        {
            foreach (var call in scope.Calls)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var declaration in _served.Linked(call.Method).Select(l => l.Method).Prepend(call.Method))
                    if (Unread(declaration))
                        Declaration(declaration);
                Surroundings(call.Method.ContainingType);
                Bodies(call);
            }
        }

        private bool Unread(ISymbol symbol) => !scope.IsOwn(symbol) && _read.Add(symbol);

        private void Surroundings(INamedTypeSymbol type)
        {
            var types = _served.TypesAround(type);
            foreach (var around in types.Where(Unread))
                Each(around.GetAttributes(), around, Place.Type);
            foreach (var ctor in type.InstanceConstructors.Where(Unread))
                Each(ctor.GetAttributes(), ctor, Place.Other);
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

        private void Bodies(ServedCall call)
        {
            var queue = new Queue<ITypeSymbol>(
                call.Method.Parameters.Where(p => !IsSupplied(p)).Select(p => p.Type));
            while (queue.Count > 0)
                foreach (var reached in Body(queue.Dequeue()))
                    queue.Enqueue(reached);
        }

        private static bool IsSupplied(IParameterSymbol parameter) =>
            ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentUserAttribute)
            || ApiGenerator.HasAttr(parameter, ParameterRoles.CurrentPatAttribute);

        private IEnumerable<ITypeSymbol> Body(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array) return [array.ElementType];
            if (type is not INamedTypeSymbol named) return [];
            var arguments = named.TypeArguments.AsEnumerable();
            var definition = named.OriginalDefinition;
            if (!IsBound(definition) || !_bodies.Add(definition)) return arguments;
            if (!scope.IsOwn(definition)) Members(definition);
            return arguments
                .Concat(definition.InstanceConstructors.SelectMany(c => c.Parameters).Select(p => p.Type))
                .Concat(Properties(definition).Select(p => p.Type))
                .Concat(definition.AllInterfaces)
                .Concat(definition.BaseType is { } below ? [below] : System.Array.Empty<ITypeSymbol>());
        }

        private static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type) =>
            type.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic);

        private bool IsBound(INamedTypeSymbol type) => type.ContainingAssembly is { } assembly
            && (scope.IsOwn(assembly) || scope.Referenced.Contains(assembly, SymbolEqualityComparer.Default));

        private void Members(INamedTypeSymbol type)
        {
            if (Unread(type)) Each(type.GetAttributes(), type, Place.Type);
            foreach (var ctor in type.InstanceConstructors.Where(Unread)) Parameters(ctor);
            foreach (var property in Properties(type).Where(Unread))
            {
                Each(property.GetAttributes(), property, Place.Other);
                if (property.SetMethod is { } setter) Parameters(setter);
            }
        }

        private void Each(ImmutableArray<AttributeData> attributes, ISymbol target, Place place)
        {
            foreach (var attribute in attributes)
                if (attribute.AttributeClass is { } type)
                    Judge(new Use(type, target, place, attribute, null));
        }
    }
}
