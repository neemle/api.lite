using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ValidEmit
{
    internal const string HoleField = "PathHole";

    private const string PathName = "path";

    private const string Nested = "__valid";

    private const string Refusal = "__validText";

    private const string Held = "__validHeld";

    private const string Item = "__validItem";

    private const string At = "__validAt";

    private const string Culture = "global::System.Globalization.CultureInfo";

    private sealed record Reach(HashSet<string> Rest, HashSet<string> Path);

    internal static IEnumerable<CsStatement> Cascade(ValidationRule rule, CsExpression subject)
    {
        yield return Cs.Block(rule.OfElements ? Elements(rule, subject) : Single(rule, subject));
    }

    private static CsStatement[] Single(ValidationRule rule, CsExpression subject)
    {
        var callee = Cs.Id(rule.Callee);
        var refused = rule.Prefixed
            ? Bound(callee.Call(Cs.Id(Nested), Hole()), Refusal)
            : Bound(callee.Call(Cs.Id(Nested), Cs.Literal(rule.Wire + ".")), Refusal);
        var answer = rule.Prefixed
            ? Cs.Id(Refusal).Member("Replace").Call(Hole(), Path(true, rule.Wire + "."))
            : Cs.Id(Refusal);
        return [Cs.If(Cs.Binary(CsOperator.AndAlso, Bound(subject, Nested), refused), Cs.Body(Cs.Return(answer)))];
    }

    private static CsStatement[] Elements(ValidationRule rule, CsExpression subject)
    {
        var loop = rule.Args[1] == ValidTargets.ShapeCollection ? Counting(rule) : Indexing(rule);
        return [Cs.If(Bound(subject, Nested), Cs.Body(loop))];
    }

    private static CsStatement[] Indexing(ValidationRule rule)
    {
        var size = rule.Args[1] == ValidTargets.ShapeArray ? "Length" : "Count";
        var element = new CsExpression(
            ExpressionKind.Index, "", new Values<CsExpression>(new[] { Cs.Id(Nested), Cs.Id(At) }));
        var more = Cs.Binary(CsOperator.LessThan, Cs.Id(At), Cs.Id(Nested).Member(size));
        var step = new Values<CsExpression>(new[] { Cs.PostIncrement(Cs.Id(At)) });
        var body = new[] { Cs.Var(Item, element) }.Concat(Refused(rule)).ToArray();
        return [Cs.For(Cs.ForVar(At, Cs.Literal(0)), more, step, Cs.Body(body))];
    }

    private static CsStatement[] Counting(ValidationRule rule) =>
    [
        Cs.Var(At, Cs.Literal(0)),
        Cs.ForEach(
            Item, Cs.Id(Nested),
            Cs.Body(Refused(rule).Append(Cs.Statement(Cs.PostIncrement(Cs.Id(At)))).ToArray())),
    ];

    private static IEnumerable<CsStatement> Refused(ValidationRule rule)
    {
        if (rule.RefusesNull)
            yield return Cs.If(CsEmit.IsNull(Cs.Id(Item)), Cs.Body(Cs.Return(Named(rule, "] must not be null"))));
        if (rule.Detached) yield break;
        var subject = Cs.Id(rule.RefusesNull ? Item : Held);
        var call = Cs.Id(rule.Callee).Call(rule.Pathless ? new[] { subject } : new[] { subject, Hole() });
        var refused = Bound(call, Refusal);
        yield return Cs.If(
            rule.RefusesNull ? refused : Cs.Binary(CsOperator.AndAlso, Bound(Cs.Id(Item), Held), refused),
            Cs.Body(Cs.Return(rule.Pathless
                ? Cs.Id(Refusal)
                : Cs.Id(Refusal).Member("Replace").Call(Hole(), Named(rule, "].")))));
    }

    private static CsExpression Named(ValidationRule rule, string closing)
    {
        var index = Cs.Id(At).Member("ToString").Call(CsEmit.TypeReference(Culture).Member("InvariantCulture"));
        var opened = Cs.Binary(CsOperator.Add, Path(rule.Prefixed, rule.Wire + "["), index);
        return Cs.Binary(CsOperator.Add, opened, Cs.Literal(closing));
    }

    private static CsExpression Hole() => Cs.Id(HoleField);

    internal static bool UsesHole(ValidationRule rule) =>
        IsValid(rule) && (rule.OfElements ? !rule.Pathless : rule.Prefixed);

    internal static CsExpression NewHole() => CsEmit.TypeReference("global::System.Guid").Member("NewGuid").Call()
        .Member("ToString").Call(Cs.Literal("N"));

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
        IEnumerable<ValidationRule> Kept(string name, ValidationRule rule)
        {
            if (!IsValid(rule) || !Closes(name, rule)) return [rule];
            if (rule.RefusesNull) return [rule with { Detached = true }];
            return [];
        }
        return [.. types.Select(type => (type.TypeFull,
            Rules: type.Rules.SelectMany(rule => Kept(type.TypeFull, rule)).ToArray()))];
    }

    internal static HashSet<string> RestTypes((string TypeFull, ValidationRule[] Rules)[] types) =>
        Reaching(types, ValidationEmit.NeedsRest);

    internal static HashSet<string> PathTypes((string TypeFull, ValidationRule[] Rules)[] types) =>
        Reaching(types, ValidationEmit.NamesField);

    private static HashSet<string> Reaching(
        (string TypeFull, ValidationRule[] Rules)[] types, Func<ValidationRule, bool> reaches)
    {
        var reached = types.Where(type => type.Rules.Any(reaches)).Select(type => type.TypeFull)
            .ToHashSet(StringComparer.Ordinal);
        bool grew;
        do
        {
            var found = types.Where(type => !reached.Contains(type.TypeFull)
                && type.Rules.Where(IsValid).Any(rule => reached.Contains(rule.Args[0]))).Select(type => type.TypeFull)
                .ToList();
            grew = found.Count > 0;
            reached.UnionWith(found);
        }
        while (grew);
        return reached;
    }

    internal static (string Name, string TypeFull, bool Path, ValidationRule[] Rules)[] Overloads(
        (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var reach = new Reach(RestTypes(types), PathTypes(types));
        var targets = types.SelectMany(type => type.Rules).Where(IsValid).Select(rule => rule.Args[0])
            .ToHashSet(StringComparer.Ordinal);
        return [.. types.SelectMany(type => Variants(type, reach, false)),
            .. types.Where(type => targets.Contains(type.TypeFull)).SelectMany(type => Variants(type, reach, true))];
    }

    private static IEnumerable<(string Name, string TypeFull, bool Path, ValidationRule[] Rules)> Variants(
        (string TypeFull, ValidationRule[] Rules) type, Reach reach, bool path)
    {
        var rules = type.Rules
            .Select(rule => rule with { Prefixed = path, Pathless = Pathless(rule, reach) }).ToArray();
        yield return ("Validate", type.TypeFull, path, rules);
        if (reach.Rest.Contains(type.TypeFull))
            yield return ("ValidateRest", type.TypeFull, path, [.. rules.Select(rule => Rested(rule, reach.Rest))]);
    }

    private static bool Pathless(ValidationRule rule, Reach reach) =>
        rule.OfElements && !reach.Path.Contains(rule.Args[0]);

    private static ValidationRule Rested(ValidationRule rule, HashSet<string> rest) => rule with
    {
        Wire = rule.Rest,
        Callee = IsValid(rule) && rest.Contains(rule.Args[0]) ? "ValidateRest" : "Validate",
    };

    private static bool IsValid(ValidationRule rule) => rule.Kind == ValidationKinds.ValidKind && !rule.Detached;

    private static CsExpression Path(bool prefixed, string text) => prefixed
        ? Cs.Binary(CsOperator.Add, Cs.Id(PathName), Cs.Literal(text))
        : Cs.Literal(text);

    private static CsExpression Bound(CsExpression value, string name) =>
        new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { value }))
        {
            Pattern = new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = name },
        };
}
