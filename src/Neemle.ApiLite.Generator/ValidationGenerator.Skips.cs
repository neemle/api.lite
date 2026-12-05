using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// APIL-39: a property of the type itself that carries a validation rule but that the generated validator cannot read as
// d.Name (static, an indexer, no getter, a getter that is private or protected) is not given a rule, since the code the
// rule would write does not compile. It is reported where it is declared, so the rule is not lost silently.
public sealed partial class ValidationGenerator
{
    internal static readonly DiagnosticDescriptor RuleOnUnreadableProperty = new(
        "APILITE032", "A validation rule is on a property the generated validator cannot read",
        "Property '{0}' of '{1}' carries Neemle.ApiLite.Validation rules that are not checked: {2}. The generated "
        + "validator reads a property from outside the type, so it can check an instance property with a public "
        + "getter, or an internal one in this assembly, and a value of this one is accepted unchecked. Give the "
        + "property such a getter, or check the value in the action.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    // The own properties with a rule the validator would have written and cannot: the rules AddRules finds on them are
    // the rules lost, so a property whose attributes make no rule is not reported.
    private static List<SkippedRule> SkippedRules(INamedTypeSymbol t) =>
        [.. t.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !Readable(p, t) && Lost(p))
            .Select(p => new SkippedRule(
                p.Name, t.ToDisplayString(), Why(p),
                p.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None))];

    // The names of the properties the type's effective rules are on, for a caller that must know the rules can be read
    // from a value it builds.
    internal static IEnumerable<string> RuledProperties(INamedTypeSymbol type) =>
        RuleSet(type).Select(r => r.Prop).Distinct(System.StringComparer.Ordinal);

    private static bool Lost(IPropertySymbol p)
    {
        var rules = new List<Rule>();
        AddRules(rules, p, false);
        return rules.Count > 0;
    }

    private static string Why(IPropertySymbol p) =>
        p.IsStatic ? "it is static"
        : p.IsIndexer ? "it is an indexer"
        : p.GetMethod is null ? "it has no getter"
        : "its getter is not public or internal";

    private static void ReportSkipped(SourceProductionContext spc, IEnumerable<SkippedRule> skipped)
    {
        foreach (var s in skipped)
            spc.ReportDiagnostic(Diagnostic.Create(RuleOnUnreadableProperty, s.Where, s.Property, s.Type, s.Why));
    }

    private sealed record SkippedRule(string Property, string Type, string Why, Location Where);
}
