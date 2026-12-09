using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Generator;

public sealed partial class ValidationGenerator
{
    internal static readonly DiagnosticDescriptor TemplateOrCodeInvalid = new(
        "APILITE041", "A validation attribute has an ErrorMessage template or a Code that is not valid",
        "The [{0}] on '{1}' has an invalid {2}: {3}. The rule is not emitted. A text holds only the placeholders "
        + "its attribute takes and is not blank, a brace written twice is a literal brace, and a Code starts with a "
        + "letter and holds letters, digits, '_', '.' and '-'.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static List<BadTemplate> BadTemplates(INamedTypeSymbol t, IAssemblySymbol assembly) =>
        [.. OwnBadTemplates(t).Concat(InheritedBadTemplates(t, assembly)).Distinct()];

    private static IEnumerable<BadTemplate> OwnBadTemplates(INamedTypeSymbol t) =>
        t.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(property => ValidationRules.Applied(property, false, ValidationKinds.All))
            .SelectMany(applied => Bad(
                applied, applied.Declared.Name, Place.Of(applied.Attribute.ApplicationSyntaxReference)));

    private static IEnumerable<BadTemplate> InheritedBadTemplates(INamedTypeSymbol t, IAssemblySymbol assembly)
    {
        var place = Place.Of(t.Locations.FirstOrDefault(location => location.IsInSource));
        return RuleProperties(t)
            .SelectMany(property => ValidationRules.Applied(property, true, ValidationKinds.All))
            .Where(applied => !ReportedWhereDeclared(applied.Kind, applied.Declared, assembly))
            .SelectMany(applied => Bad(applied, Member(applied.Declared), place));
    }

    private static IEnumerable<BadTemplate> Bad(
        (ValidationKind Kind, AttributeData Attribute, IPropertySymbol Declared) applied, string member, Place place) =>
        ValidationTexts.Check(applied.Kind, applied.Attribute) is { } problem
            ? [new BadTemplate(applied.Attribute.AttributeClass!.Name.Replace("Attribute", ""), member, problem, place)]
            : [];

    private static bool ReportedWhereDeclared(
        ValidationKind kind, IPropertySymbol declared, IAssemblySymbol assembly) =>
        InSource(declared.ContainingType.OriginalDefinition, assembly)
        && kind.Accepts(declared.OriginalDefinition.Type);

    private static string Member(IPropertySymbol declared) =>
        declared.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." + declared.Name;

    private static void ReportBadTemplates(SourceProductionContext spc, IEnumerable<BadTemplate> bad)
    {
        foreach (var template in bad)
            spc.ReportDiagnostic(Diagnostic.Create(
                TemplateOrCodeInvalid, template.Place.Where(), template.Attribute, template.Property,
                template.Problem.Part, template.Problem.Why));
    }

    internal sealed record BadTemplate(string Attribute, string Property, TextProblem Problem, Place Place);

    internal sealed record Place(
        string Path, int Start, int Length, int StartLine, int StartColumn, int EndLine, int EndColumn)
    {
        internal static Place Of(SyntaxReference? reference) =>
            Of(reference is null ? null : reference.SyntaxTree.GetLocation(reference.Span));

        internal static Place Of(Location? location)
        {
            if (location is not { IsInSource: true }) return new Place("", 0, 0, 0, 0, 0, 0);
            var span = location.GetLineSpan().Span;
            return new Place(
                location.SourceTree!.FilePath, location.SourceSpan.Start, location.SourceSpan.Length,
                span.Start.Line, span.Start.Character, span.End.Line, span.End.Character);
        }

        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
