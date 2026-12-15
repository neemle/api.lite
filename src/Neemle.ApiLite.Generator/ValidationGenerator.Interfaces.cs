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
        INamedTypeSymbol type, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds)
    {
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct) || type.IsAbstract) return [];
        var read = ValidationGenerator.RuleProperties(type).ToList();
        return type.AllInterfaces.SelectMany(i => i.GetMembers().OfType<IPropertySymbol>())
            .Where(declared => !declared.IsStatic)
            .Select(declared => (declared, type.FindImplementationForInterfaceMember(declared)))
            .Where(found => !Restated(Owed(found.declared, assembly, kinds), found.Item2, read, kinds)
                && !ReportedByABase(type, assembly, found.declared, found.Item2));
    }

    private static bool ReportedByABase(
        INamedTypeSymbol type, IAssemblySymbol assembly, IPropertySymbol declared, ISymbol? implementation)
    {
        for (var x = type.BaseType; x is not null; x = x.BaseType)
            if (IsScanned(x, assembly) && SymbolEqualityComparer.Default.Equals(
                    x.FindImplementationForInterfaceMember(declared), implementation))
                return true;
        return false;
    }

    private static bool IsScanned(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        !type.IsAbstract && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly);

    private static List<string> Owed(
        IPropertySymbol declared, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        [.. ValidationRules.Declaring(declared, false, kinds)
            .Where(rule => !ValidationGenerator.Diagnosed(declared, rule.Kind, assembly))
            .Select(rule => Signature(rule.Attribute))];

    private static bool Restated(
        List<string> owed, ISymbol? implementation, List<IPropertySymbol> read, IReadOnlyList<ValidationKind> kinds)
    {
        if (owed.Count == 0) return true;
        if (implementation is not IPropertySymbol held || held.ContainingType.TypeKind == TypeKind.Interface)
            return false;
        var holder = read.FirstOrDefault(
            property => ValidationGenerator.Chain(property).Contains(held, SymbolEqualityComparer.Default)) ?? held;
        var stated = new HashSet<string>(
            ValidationRules.Applied(holder, true, kinds).Select(rule => Signature(rule.Attribute)));
        return owed.All(stated.Contains);
    }

    private static string Signature(AttributeData attribute) =>
        attribute.ClassName()
        + "(" + string.Join(",", attribute.ConstructorArguments.Select(argument => argument.ToCSharpString())) + ")"
        + ValidationKind.NamedFlag(attribute, NumericBounds.ExclusiveName);
}
