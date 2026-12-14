using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static class ConstructorParameterRules
{
    internal static readonly DiagnosticDescriptor AttributeOnParameter = new(
        "APILITE049", "A validation attribute is on a constructor parameter, where nothing reads it",
        "The [{0}] on parameter '{1}' of '{2}' checks nothing: the validator reads the attributes of properties only. "
        + "{3}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private const string PropertyAdvice = "Put the attribute on the property that holds the value, or remove it";

    internal static IEnumerable<ValidationGenerator.ParameterRule> Read(
        Compilation compilation, INamedTypeSymbol type, IReadOnlyList<ValidationKind> kinds) =>
        type.InstanceConstructors.SelectMany(constructor => constructor.Parameters)
            .SelectMany(parameter => Read(compilation, type, parameter, kinds));

    private static IEnumerable<ValidationGenerator.ParameterRule> Read(
        Compilation compilation, INamedTypeSymbol type, IParameterSymbol parameter,
        IReadOnlyList<ValidationKind> kinds)
    {
        var written = parameter.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<ParameterSyntax>()
            .FirstOrDefault();
        var made = MakesProperty(type, parameter.Name, written);
        var shown = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        return Attributes(compilation, parameter, made ? null : written)
            .Where(found => kinds.Any(kind => kind.MetadataName == AttributeNames.DisplayName(found.Class)))
            .Select(found =>
            {
                var name = ValidationGenerator.AttributeName(found.Class!);
                var advice = made ? "On this record, write [property: " + name + "(...)]" : PropertyAdvice;
                return new ValidationGenerator.ParameterRule(name, parameter.Name, shown, advice, found.Place);
            });
    }

    private static bool MakesProperty(INamedTypeSymbol type, string name, ParameterSyntax? written) =>
        type.GetMembers(name).OfType<IPropertySymbol>()
            .SelectMany(property => property.DeclaringSyntaxReferences)
            .Any(reference => reference.GetSyntax() == written);

    private static IEnumerable<(INamedTypeSymbol? Class, ValidationGenerator.Place Place)> Attributes(
        Compilation compilation, IParameterSymbol parameter, ParameterSyntax? ignoredIn)
    {
        foreach (var attribute in parameter.GetAttributes())
            yield return (attribute.AttributeClass,
                ValidationGenerator.Place.Of(attribute.ApplicationSyntaxReference));
        if (ignoredIn is null) yield break;
        foreach (var (type, attribute) in IgnoredTargets(compilation, ignoredIn))
            yield return (type, ValidationGenerator.Place.Of(attribute.GetLocation()));
    }

    internal static IEnumerable<(INamedTypeSymbol? Class, AttributeSyntax Written)> IgnoredTargets(
        Compilation compilation, ParameterSyntax parameter) =>
        parameter.AttributeLists
            .Where(list => list.Target?.Identifier.ValueText is "property" or "field")
            .SelectMany(list => list.Attributes)
            .Select(attribute => (
                compilation.GetSemanticModel(attribute.SyntaxTree).GetTypeInfo(attribute).Type as INamedTypeSymbol,
                attribute));

    internal static void Report(SourceProductionContext spc, IEnumerable<ValidationGenerator.ParameterRule> rules)
    {
        foreach (var rule in rules)
            spc.ReportDiagnostic(Diagnostic.Create(
                AttributeOnParameter, rule.Place.Where(), rule.Attribute, rule.Parameter, rule.Type, rule.Advice));
    }
}
