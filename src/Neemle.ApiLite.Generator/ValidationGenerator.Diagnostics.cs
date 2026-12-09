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

    private static List<BadTemplate> BadTemplates(INamedTypeSymbol t) =>
        [.. t.GetMembers().OfType<IPropertySymbol>().SelectMany(BadTemplates)];

    private static IEnumerable<BadTemplate> BadTemplates(IPropertySymbol property) =>
        ValidationRules.Applied(property, false, ValidationKinds.All)
            .Select(applied => (applied.Attribute, Problem: ValidationTexts.Check(applied.Kind, applied.Attribute)))
            .Where(found => found.Problem is not null)
            .Select(found => new BadTemplate(
                found.Attribute.AttributeClass!.Name.Replace("Attribute", ""), property.Name, found.Problem!,
                Place.Of(found.Attribute.ApplicationSyntaxReference)));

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
        internal static Place Of(SyntaxReference? reference)
        {
            if (reference is null) return new Place("", 0, 0, 0, 0, 0, 0);
            var span = reference.SyntaxTree.GetLocation(reference.Span).GetLineSpan().Span;
            return new Place(
                reference.SyntaxTree.FilePath, reference.Span.Start, reference.Span.Length,
                span.Start.Line, span.Start.Character, span.End.Line, span.End.Character);
        }

        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
