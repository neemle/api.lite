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
        var read = ValidationGenerator.RuleProperties(type).ToList();
        return type.AllInterfaces.SelectMany(i => i.GetMembers().OfType<IPropertySymbol>())
            .Where(declared => !declared.IsStatic)
            .Select(declared => new Found(
                declared, type.FindImplementationForInterfaceMember(declared), Owed(declared, assembly, kinds)))
            .Where(found => !Restated(found, read, kinds)
                && !(once && ReportedByABase(type, assembly, kinds, found)))
            .Select(found => (found.Declared, found.Implementation));
    }

    private sealed record Found(IPropertySymbol Declared, ISymbol? Implementation, List<string> Owed);

    private static bool ReportedByABase(
        INamedTypeSymbol type, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds, Found found)
    {
        for (var x = type.BaseType; x is not null; x = x.BaseType)
            if (IsScanned(x, assembly)
                && SymbolEqualityComparer.Default.Equals(
                    x.FindImplementationForInterfaceMember(found.Declared), found.Implementation)
                && JudgedAlike(x, assembly, kinds, found))
                return true;
        return false;
    }

    private static bool JudgedAlike(
        INamedTypeSymbol x, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds, Found found) =>
        !x.IsGenericType || x.OriginalDefinition.AllInterfaces
            .Where(i => SymbolEqualityComparer.Default.Equals(
                i.OriginalDefinition, found.Declared.ContainingType.OriginalDefinition))
            .SelectMany(i => i.GetMembers(found.Declared.Name).OfType<IPropertySymbol>())
            .Any(open => found.Owed.All(Owed(open, assembly, kinds).Contains));

    private static bool IsScanned(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        !type.IsAbstract && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly);

    private static List<string> Owed(
        IPropertySymbol declared, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. ValidationRules.Declaring(declared, false, kinds)
            .Where(rule => !ValidationGenerator.Diagnosed(declared, rule.Kind, assembly))
            .Select(rule => Signature(rule.Attribute))];

    private static bool Restated(Found found, List<IPropertySymbol> read, IReadOnlyList<ValidationKind> kinds)
    {
        if (found.Owed.Count == 0) return true;
        if (found.Implementation is not IPropertySymbol held || held.ContainingType.TypeKind == TypeKind.Interface)
            return false;
        var holder = read.FirstOrDefault(
            property => ValidationGenerator.Chain(property).Contains(held, SymbolEqualityComparer.Default)) ?? held;
        var stated = new HashSet<string>(
            ValidationRules.Applied(holder, true, kinds).Select(rule => Signature(rule.Attribute)));
        return found.Owed.All(stated.Contains);
    }

    private static string Signature(AttributeData attribute) =>
        attribute.ClassName()
        + "(" + string.Join(",", attribute.ConstructorArguments.Select(argument => argument.ToCSharpString())) + ")"
        + ValidationKind.NamedFlag(attribute, NumericBounds.ExclusiveName);
}
