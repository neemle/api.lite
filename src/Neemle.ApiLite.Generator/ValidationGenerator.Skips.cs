using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Generator;

public sealed partial class ValidationGenerator
{
    internal static readonly DiagnosticDescriptor RuleOnUnreadableProperty = new(
        "APILITE032", "A validation rule is on a property the generated validator cannot read",
        "The {0} of '{1}' carries Neemle.ApiLite.Validation rules that are not checked: {2}. The generated "
        + "validator reads a property from outside the type, so it can check an instance property with a public "
        + "getter, or an internal one in this assembly, and a value of this one is accepted unchecked. {3}.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    private static List<SkippedRule> SkippedRules(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds)
    {
        var members = EffectiveProperties(t).ToList();
        var overridden = new HashSet<ISymbol>(
            members.Select(p => p.OverriddenProperty).OfType<IPropertySymbol>(), SymbolEqualityComparer.Default);
        return
        [
            .. members
                .Where(p => !overridden.Contains(p) && !Readable(p, t))
                .Select(p => SymbolEqualityComparer.Default.Equals(p.ContainingType, t)
                    ? OwnSkip(p, t, kinds)
                    : InheritedSkip(p, t, assembly, kinds))
                .OfType<SkippedRule>(),
        ];
    }

    private static SkippedRule? OwnSkip(
        IPropertySymbol p, INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds) =>
        ReportsItself(p, kinds) ? Skipped(p, t) : null;

    private static SkippedRule? InheritedSkip(
        IPropertySymbol p, INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds)
    {
        if (InSource(p.ContainingType.OriginalDefinition, assembly) && ReportsItself(p.OriginalDefinition, kinds))
            return null;
        if (ValidationRules.Declaring(p, true, kinds).All(rule => Diagnosed(rule.Declared, rule.Kind, assembly)))
            return null;
        var place = Place.Of(t.Locations.First(location => location.IsInSource));
        return new SkippedRule(
            Member(p), t.ToDisplayString(), Why(p, t.ContainingAssembly), place.Path, place.Start, place.Length,
            place.StartLine, place.StartColumn, place.EndLine, place.EndColumn)
        {
            External = External(p, t.ContainingAssembly),
        };
    }

    private static bool ReportsItself(IPropertySymbol p, IReadOnlyList<ValidationKind> kinds) =>
        Lost(p, kinds)
        || ValidationRules.Declaring(p, true, kinds)
            .Any(rule => Foreign(rule.Declared, p.ContainingAssembly));

    private static bool Diagnosed(IPropertySymbol declared, ValidationKind kind, IAssemblySymbol assembly)
    {
        if (!InSource(declared.ContainingType.OriginalDefinition, assembly)) return false;
        var written = declared.OriginalDefinition;
        return ValidationRules.Refused(written, false, [kind]).Any()
            || ValidationRules.Judged(written, false, [kind])
                .Any(rule => kind.BoundProblem?.Invoke(written.Type, rule.Attribute) is not null)
            || ValidationRules.Applied(written, false, [kind])
                .Any(rule => ValidationTexts.Check(kind, rule.Attribute) is not null);
    }

    internal static SkippedRule Skipped(IPropertySymbol p, INamedTypeSymbol t)
    {
        var why = Why(p, t.ContainingAssembly);
        var external = External(p, t.ContainingAssembly);
        var where = p.Locations.FirstOrDefault(l => l.IsInSource);
        if (where is null)
            return new SkippedRule(p.Name, t.ToDisplayString(), why, "", 0, 0, 0, 0, 0, 0) { External = external };
        var lines = where.GetLineSpan().Span;
        return new SkippedRule(
            p.Name, t.ToDisplayString(), why, where.SourceTree!.FilePath, where.SourceSpan.Start,
            where.SourceSpan.Length, lines.Start.Line, lines.Start.Character, lines.End.Line, lines.End.Character)
        {
            External = external,
        };
    }

    internal static IEnumerable<string> RuledProperties(INamedTypeSymbol type) =>
        RuledProperties(type, ValidationKinds.All);

    internal static IEnumerable<string> RuledProperties(INamedTypeSymbol type, IReadOnlyList<ValidationKind> kinds) =>
        RuleSet(type, kinds).Select(r => r.Member).Distinct(System.StringComparer.Ordinal);

    private static bool Lost(IPropertySymbol p, IReadOnlyList<ValidationKind> kinds) =>
        ValidationRules.Read(p, true, kinds).Count > 0;

    private static bool Foreign(ISymbol symbol, IAssemblySymbol assembly) =>
        !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, assembly);

    private static bool External(IPropertySymbol p, IAssemblySymbol assembly) =>
        Chain(p).Any(declared => Foreign(declared, assembly));

    private static string Why(IPropertySymbol p, IAssemblySymbol assembly)
    {
        if (p.IsStatic) return "it is static";
        if (p.IsIndexer) return "it is an indexer";
        if (Getter(p) is not { } get)
            return External(p, assembly) ? "it has no getter this assembly can see" : "it has no getter";
        return get.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
            ? "its getter is internal to another assembly"
            : "its getter is not public or internal";
    }

    private static string Advice(string why, bool external) => why switch
    {
        "it is static" => "Make it an instance property, or check the value in the action",
        "it is an indexer" => "Put the rule on a property the validator can read, or check the value in the action",
        _ when external => "Give the property a public getter, or check the value in the action",
        _ => "Give the property a public or internal getter, or check the value in the action",
    };

    private static void ReportSkipped(SourceProductionContext spc, IEnumerable<SkippedRule> skipped)
    {
        foreach (var s in skipped)
            spc.ReportDiagnostic(Diagnostic.Create(
                RuleOnUnreadableProperty, s.Where(), s.Property == "this[]" ? "indexer" : $"property '{s.Property}'",
                s.Type, s.Why, Advice(s.Why, s.External)));
    }

    internal sealed record SkippedRule(
        string Property, string Type, string Why, string Path, int Start, int Length,
        int StartLine, int StartColumn, int EndLine, int EndColumn)
    {
        internal bool External { get; init; }

        internal Location Where() => Length == 0
            ? Location.None
            : Location.Create(
                Path, new TextSpan(Start, Length),
                new LinePositionSpan(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn)));
    }
}
