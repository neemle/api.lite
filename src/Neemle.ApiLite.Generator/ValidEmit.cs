using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ValidEmit
{
    private const string PathName = "path";

    private const string Nested = "__valid";

    private const string Refusal = "__validText";

    internal static IEnumerable<CsStatement> Cascade(ValidationRule rule, CsExpression subject)
    {
        var prefix = Path(rule.Prefixed, rule.Wire + ".");
        var call = Cs.Id(rule.Callee).Call(Cs.Id(Nested), prefix);
        yield return Cs.Block(Cs.If(
            Cs.Binary(CsOperator.AndAlso, Bound(subject, Nested), Bound(call, Refusal)),
            Cs.Body(Cs.Return(Cs.Id(Refusal)))));
    }

    internal static CsExpression Prefixed(IReadOnlyList<TemplateSegment> segments, string wire) => segments
        .Select(segment => segment.Placeholder == TemplatePlaceholder.Field
            ? Path(true, wire)
            : Cs.Literal(segment.Text))
        .DefaultIfEmpty(Cs.Literal(""))
        .Aggregate((left, right) => Cs.Binary(CsOperator.Add, left, right));

    internal static (string TypeFull, ValidationRule[] Rules)[] Acyclic(
        (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var edges = types.ToLookup(type => type.TypeFull, StringComparer.Ordinal);
        IEnumerable<string> Next(string name) => edges[name].SelectMany(type => type.Rules).Where(IsValid)
            .Select(rule => rule.Args[0]);
        bool Closes(string name, ValidationRule rule) =>
            ValidTargets.Visit(rule.Args[0], Next, StringComparer.Ordinal).Contains(name);
        return [.. types.Select(type => (type.TypeFull,
            Rules: type.Rules.Where(rule => !IsValid(rule) || !Closes(type.TypeFull, rule)).ToArray()))];
    }

    internal static HashSet<string> RestTypes((string TypeFull, ValidationRule[] Rules)[] types)
    {
        var rest = types.Where(type => type.Rules.Any(ValidationEmit.NeedsRest)).Select(type => type.TypeFull)
            .ToHashSet(StringComparer.Ordinal);
        bool grew;
        do
        {
            var found = types.Where(type => !rest.Contains(type.TypeFull)
                && type.Rules.Where(IsValid).Any(rule => rest.Contains(rule.Args[0]))).Select(type => type.TypeFull)
                .ToList();
            grew = found.Count > 0;
            rest.UnionWith(found);
        }
        while (grew);
        return rest;
    }

    internal static (string Name, string TypeFull, bool Path, ValidationRule[] Rules)[] Overloads(
        (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var rest = RestTypes(types);
        var targets = types.SelectMany(type => type.Rules).Where(IsValid).Select(rule => rule.Args[0])
            .ToHashSet(StringComparer.Ordinal);
        return [.. types.SelectMany(type => Variants(type, rest, false)),
            .. types.Where(type => targets.Contains(type.TypeFull)).SelectMany(type => Variants(type, rest, true))];
    }

    private static IEnumerable<(string Name, string TypeFull, bool Path, ValidationRule[] Rules)> Variants(
        (string TypeFull, ValidationRule[] Rules) type, HashSet<string> rest, bool path)
    {
        var rules = type.Rules.Select(rule => rule with { Prefixed = path }).ToArray();
        yield return ("Validate", type.TypeFull, path, rules);
        if (rest.Contains(type.TypeFull))
            yield return ("ValidateRest", type.TypeFull, path, [.. rules.Select(rule => Rested(rule, rest))]);
    }

    private static ValidationRule Rested(ValidationRule rule, HashSet<string> rest) => rule with
    {
        Wire = rule.Rest,
        Callee = IsValid(rule) && rest.Contains(rule.Args[0]) ? "ValidateRest" : "Validate",
    };

    private static bool IsValid(ValidationRule rule) => rule.Kind == ValidationKinds.ValidKind;

    private static CsExpression Path(bool prefixed, string text) => prefixed
        ? Cs.Binary(CsOperator.Add, Cs.Id(PathName), Cs.Literal(text))
        : Cs.Literal(text);

    private static CsExpression Bound(CsExpression value, string name) =>
        new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { value }))
        {
            Pattern = new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = name },
        };
}
