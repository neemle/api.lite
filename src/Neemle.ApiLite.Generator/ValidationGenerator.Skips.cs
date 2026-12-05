using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Generator;

// APIL-39: a property of the type itself that carries a validation rule but that the generated validator cannot read as
// d.Name (static, an indexer, no getter, a getter that is private or protected) is not given a rule, since the code the
// rule would write does not compile. It is reported where it is declared, so the rule is not lost silently.
public sealed partial class ValidationGenerator
{
    internal static readonly DiagnosticDescriptor RuleOnUnreadableProperty = new(
        "APILITE032", "A validation rule is on a property the generated validator cannot read",
        "The {0} of '{1}' carries Neemle.ApiLite.Validation rules that are not checked: {2}. The generated "
        + "validator reads a property from outside the type, so it can check an instance property with a public "
        + "getter, or an internal one in this assembly, and a value of this one is accepted unchecked. {3}.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    // The own properties with a rule the validator would have written and cannot: the rules AddRules finds on them are
    // the rules lost, so a property whose attributes make no rule is not reported. The place is carried as the file,
    // the span and its line positions, values that compare equal run to run, and not as a Location, which holds the
    // syntax tree of one compilation and would make every edit of the file a change of the model.
    private static List<SkippedRule> SkippedRules(INamedTypeSymbol t) =>
        [.. t.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !Readable(p, t) && Lost(p))
            .Select(p => Skipped(p, t))];

    private static SkippedRule Skipped(IPropertySymbol p, INamedTypeSymbol t)
    {
        var where = p.Locations.FirstOrDefault(l => l.IsInSource);
        if (where is null) return new SkippedRule(p.Name, t.ToDisplayString(), Why(p), "", 0, 0, 0, 0, 0, 0);
        var lines = where.GetLineSpan().Span;
        return new SkippedRule(
            p.Name, t.ToDisplayString(), Why(p), where.SourceTree!.FilePath, where.SourceSpan.Start,
            where.SourceSpan.Length, lines.Start.Line, lines.Start.Character, lines.End.Line, lines.End.Character);
    }

    // The names of the properties the type's effective rules are on, for a caller that must know the rules can be read
    // from a value it builds.
    internal static IEnumerable<string> RuledProperties(INamedTypeSymbol type) =>
        RuleSet(type).Select(r => r.Prop).Distinct(System.StringComparer.Ordinal);

    private static bool Lost(IPropertySymbol p)
    {
        var rules = new List<Rule>();
        // Inherited too: an override that declares only a setter hides the base property, and its base rules are lost.
        AddRules(rules, p, true);
        return rules.Count > 0;
    }

    private static string Why(IPropertySymbol p) =>
        p.IsStatic ? "it is static"
        : p.IsIndexer ? "it is an indexer"
        : p.GetMethod is null ? "it has no getter"
        : "its getter is not public or internal";

    // What to do about it depends on why the property cannot be read: a getter is no help to a static property or an
    // indexer.
    private static string Advice(string why) => why switch
    {
        "it is static" => "Make it an instance property, or check the value in the action",
        "it is an indexer" => "Put the rule on a property the validator can read, or check the value in the action",
        _ => "Give the property a public or internal getter, or check the value in the action",
    };

    private static void ReportSkipped(SourceProductionContext spc, IEnumerable<SkippedRule> skipped)
    {
        foreach (var s in skipped)
            spc.ReportDiagnostic(Diagnostic.Create(
                RuleOnUnreadableProperty, s.Where(), s.Property == "this[]" ? "indexer" : $"property '{s.Property}'",
                s.Type, s.Why, Advice(s.Why)));
    }

    // Numbers and text only, so the model compares by value: the place is the file, the span (start and length) and the
    // line positions of its two ends.
    private sealed record SkippedRule(
        string Property, string Type, string Why, string Path, int Start, int Length,
        int StartLine, int StartColumn, int EndLine, int EndColumn)
    {
        // A property with no source location has an empty span; a file path may be empty (a tree parsed without one).
        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
