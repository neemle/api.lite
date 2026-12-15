using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Generator;

internal static class InterfaceRules
{
    internal const string Why = "it is declared on an interface";

    internal const string Advice =
        "Write the same attributes on the property of the type that implements it, or check the value in the action";

    internal static IEnumerable<(IPropertySymbol Declared, ISymbol? Implementation)> Unread(
        INamedTypeSymbol type, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds, bool once)
    {
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsAbstract) return [];
        return type.AllInterfaces.SelectMany(i => i.GetMembers().OfType<IPropertySymbol>())
            .Where(declared => !declared.IsStatic)
            .Select(declared => (Declared: declared, View: Viewed(type, declared, assembly, kinds)))
            .Where(found => found.View.Unstated.Count > 0
                && !(once && ReportedByABase(type, assembly, kinds, found.Declared, found.View)))
            .Select(found => (found.Declared, found.View.Implementation));
    }

    private sealed record View(ISymbol? Implementation, List<string> Unstated);

    private static View Viewed(
        INamedTypeSymbol type, IPropertySymbol declared, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds)
    {
        var owed = Owed(declared, assembly, kinds);
        var implementation = type.FindImplementationForInterfaceMember(declared);
        if (owed.Count == 0 || implementation is not IPropertySymbol held
            || held.ContainingType.TypeKind == TypeKind.Interface)
            return new View(implementation, owed);
        var holder = ValidationGenerator.RuleProperties(type).FirstOrDefault(property => property.Name == held.Name)
            ?? held;
        var stated = ValidationRules.Declaring(holder, true, kinds).Select(rule => Signature(rule.Attribute));
        return new View(implementation, [.. owed.Except(stated)]);
    }

    private static bool ReportedByABase(
        INamedTypeSymbol type, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds,
        IPropertySymbol declared, View heir)
    {
        foreach (var x in Bases(type))
            if (IsScanned(x, assembly) && Covers(x, assembly, kinds, declared, heir))
                return true;
        return false;
    }

    private static bool Covers(
        INamedTypeSymbol x, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds,
        IPropertySymbol declared, View heir)
    {
        foreach (var open in SeenFrom(x, declared))
        {
            var view = Viewed(x.OriginalDefinition, open, assembly, kinds);
            if (Same(view.Implementation, heir.Implementation) && heir.Unstated.All(view.Unstated.Contains))
                return true;
        }
        return false;
    }

    private static IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol type)
    {
        for (var x = type.BaseType; x is not null; x = x.BaseType) yield return x;
    }

    private static IEnumerable<IPropertySymbol> SeenFrom(INamedTypeSymbol x, IPropertySymbol declared) =>
        x.OriginalDefinition.AllInterfaces
            .Where(i => SymbolEqualityComparer.Default.Equals(
                i.OriginalDefinition, declared.ContainingType.OriginalDefinition))
            .SelectMany(i => i.GetMembers(declared.Name).OfType<IPropertySymbol>());

    private static bool Same(ISymbol? one, ISymbol? other) =>
        SymbolEqualityComparer.Default.Equals(one?.OriginalDefinition, other?.OriginalDefinition);

    private static bool IsScanned(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        !type.IsAbstract && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly);

    private static List<string> Owed(
        IPropertySymbol declared, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. ValidationRules.Declaring(declared, false, kinds)
            .Where(rule => !ValidationGenerator.Diagnosed(declared, rule.Kind, assembly))
            .Select(rule => Signature(rule.Attribute))];

    private static string Signature(AttributeData attribute) =>
        attribute.ClassName()
        + "(" + string.Join(",", attribute.ConstructorArguments.Select(argument => argument.ToCSharpString())) + ")"
        + ValidationKind.NamedFlag(attribute, NumericBounds.ExclusiveName);
}
