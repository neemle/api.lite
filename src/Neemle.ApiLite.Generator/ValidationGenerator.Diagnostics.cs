using System;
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

    internal static readonly DiagnosticDescriptor TypeNotTaken = new(
        "APILITE042", "A validation attribute is on a member of a type it does not take",
        "The [{0}] on '{1}' cannot check a member of type '{2}': it takes {3}. {4}.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor PatternRefused = new(
        "APILITE043", "A [Pattern] holds a pattern the validator cannot use",
        "The [{0}] on '{1}' holds a pattern the validator cannot use ({2}). The rule is not emitted. A pattern is "
        + "not empty, holds at most " + PatternCheck.MaxLength + " characters and is one the .NET NonBacktracking "
        + "engine builds.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor CheckRefused = new(
        "APILITE044", "A [Check] names a method that cannot be resolved",
        "The [{0}] on '{1}' names a method that cannot be resolved for a call. {2} The rule is not emitted.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor PropertyValueRefused = new(
        "APILITE046", "A validation build property holds a value it does not accept",
        "{0} is '{1}'; it must be {2}. '{3}' is used.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ApiParamContradictsRule = new(
        "APILITE047", "A body member states one constraint twice with two values",
        "'{0}.{1}' states '{2}' by a validation attribute and by [ApiParam], and they differ. The validation "
        + "attribute is what is checked and published; remove the constraint from [ApiParam], or make the two agree.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ApiParamRepeatsRule = new(
        "APILITE048", "A body member states one constraint twice",
        "'{0}.{1}' states '{2}' both by a validation attribute and by [ApiParam]. The validation attribute is what "
        + "is checked and published; remove the constraint from [ApiParam].",
        "ApiLite", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor ApiParamUnread = new(
        "APILITE069", "A body member has an [ApiParam] argument the generator cannot read",
        "'{0}.{1}' has an [ApiParam] that cannot be honoured as written: {2} holds a value the generator cannot "
        + "read, such as a constant another source generator writes, which a generator does not see. Write each "
        + "value as a literal or a const that is not generated, and name only types that are not generated.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static DiagnosticDescriptor Described(bool? equal) =>
        equal is null ? ApiParamUnread : equal.Value ? ApiParamRepeatsRule : ApiParamContradictsRule;

    internal static readonly DiagnosticDescriptor NestedCycle = new(
        "APILITE045", "A [Valid] member is on a cycle of nested objects",
        "The [Valid] on '{0}' is on a cycle of nested objects ({1}), so the generated validator does not follow it. "
        + "Remove [Valid] on a member of the cycle and check that value in the action, or break the cycle.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static void ReportCycles(
        SourceProductionContext spc, ValidatedType[] models, (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var written = models.SelectMany(model => model.Valids
                .Select(valid => (Key: (model.TypeFull, valid.Member), valid.At)))
            .ToLookup(valid => valid.Key, valid => valid.At);
        foreach (var (holder, rule, name, path) in ValidCycles.Find(types))
            spc.ReportDiagnostic(Diagnostic.Create(
                NestedCycle, written[(holder, rule.Member)].First().Where(), name, path));
    }

    private const string TypeAdvice = "Give the member a type the attribute takes, or remove the attribute";

    private const string ArgumentAdvice = "Change what the attribute is written with, or remove the attribute";

    private const string Omitted = "The rule is not emitted. ";

    internal static string AttributeName(AttributeData attribute) => AttributeName(attribute.AttributeClass!);

    internal static string AttributeName(INamedTypeSymbol attribute) => attribute.Name.Replace("Attribute", "");

    private static void ReportBadTemplates(SourceProductionContext spc, IEnumerable<BadTemplate> bad)
    {
        foreach (var template in bad)
            spc.ReportDiagnostic(Diagnostic.Create(
                TemplateOrCodeInvalid, template.Place.Where(), template.Attribute, template.Property,
                template.Problem.Part, template.Problem.Why));
    }

    internal static Diagnostic Describe(RefusedRule refused) => refused.OfCheck
        ? Diagnostic.Create(
            CheckRefused, refused.Place.Where(), refused.Attribute, refused.Property, refused.Accepted)
        : refused.OfPattern
        ? Diagnostic.Create(
            PatternRefused, refused.Place.Where(), refused.Attribute, refused.Property, refused.Accepted)
        : Diagnostic.Create(
            TypeNotTaken, refused.Place.Where(), refused.Attribute, refused.Property, refused.Type, refused.Accepted,
            Advice(refused));

    private static string Advice(RefusedRule refused) =>
        (refused.Written ? "" : Omitted)
        + (refused.OfValid ? ValidTargets.Remedy : refused.OfArguments ? ArgumentAdvice : TypeAdvice);

    private static void ReportRefusals(SourceProductionContext spc, IEnumerable<RefusedRule> refused)
    {
        foreach (var rule in refused) spc.ReportDiagnostic(Describe(rule));
    }

    internal sealed record RefusedRule(string Attribute, string Property, string Type, string Accepted, Place Place)
    {
        internal bool OfArguments { get; init; }

        internal bool OfPattern { get; init; }

        internal bool OfCheck { get; init; }

        internal bool OfValid { get; init; }

        internal bool Written { get; init; }
    }

    internal sealed record ParameterRule(
        string Attribute, string Parameter, string Type, string Advice, Place Place);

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

        internal static Place OfType(INamedTypeSymbol type) =>
            Of(type.Locations.FirstOrDefault(location => location.IsInSource));

        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
