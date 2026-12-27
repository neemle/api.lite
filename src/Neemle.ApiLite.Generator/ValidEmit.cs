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

    private const string Sink = "sink";

    private const string Field = "__validField";

    private sealed record Reach(HashSet<string> Rest, HashSet<string> Path);

    internal static IEnumerable<CsStatement> Cascade(ValidationRule rule, CsExpression subject)
    {
        yield return Cs.Block(rule.OfElements ? Elements(rule, subject) : Single(rule, subject));
    }

    private static CsStatement[] Single(ValidationRule rule, CsExpression subject)
    {
        var callee = Cs.Id(rule.Callee);
        var refused = Bound(callee.Call(Cs.Id(Nested), rule.Prefixed ? Hole() : Cs.Literal(rule.Wire + ".")), Refusal);
        var answer = Answer(rule.Prefixed, Path(true, rule.Wire + "."));
        return [Cs.If(Cs.Binary(CsOperator.AndAlso, Bound(subject, Nested), refused), Cs.Body(Cs.Return(answer)))];
    }

    private static CsStatement[] Elements(ValidationRule rule, CsExpression subject) =>
        Looped(rule, subject, Refused(rule));

    private static CsStatement[] Looped(ValidationRule rule, CsExpression subject, IEnumerable<CsStatement> each)
    {
        var loop = rule.Args[1] == ValidTargets.ShapeCollection ? Counting(each) : Indexing(rule, each);
        return [Cs.If(Bound(subject, Nested), Cs.Body(loop))];
    }

    // The collecting form of the cascade (APIL-153). The sink keeps the path, so no hole is replaced and no text is
    // built for a member without errors; a sink that dropped an error ends the walk.
    internal static IEnumerable<CsStatement> Gathered(ValidationRule rule, CsExpression subject)
    {
        yield return Cs.Block(rule.OfElements
            ? Looped(rule, subject, Gathering(rule))
            :
            [
                Cs.If(Bound(subject, Nested), Cs.Body(Entered(rule, Cs.Id(Nested), Cs.Literal(rule.Wire)))),
            ]);
    }

    private static CsStatement[] Entered(ValidationRule rule, CsExpression value, params CsExpression[] segment) =>
    [
        Cs.Statement(Cs.Id(Sink).Member("Enter").Call(segment)),
        Cs.Statement(Cs.Id("Collect" + rule.Callee.Substring("Validate".Length)).Call(value, Cs.Id(Sink))),
        Cs.Statement(Cs.Id(Sink).Member("Leave").Call()),
        Stop(),
    ];

    private static CsStatement Stop() => Cs.If(
        Cs.Binary(CsOperator.LessThan, Cs.Id(Sink).Member("Count"), Cs.Literal(0)), Cs.Body(Cs.Return()));

    // What Validate does with one element, collected: a null its type refuses is one error with Validate's text.
    private static IEnumerable<CsStatement> Gathering(ValidationRule rule)
    {
        if (rule.RefusesNull && rule.Wire.Length == 0)
        {
            var index = Cs.Id(At).Member("ToString").Call(CsEmit.TypeReference(Culture).Member("InvariantCulture"));
            var element = Cs.Binary(
                CsOperator.Add, Cs.Binary(CsOperator.Add, Cs.Literal(rule.Wire + "["), index), Cs.Literal("]"));
            var text = Cs.Binary(CsOperator.Add, Cs.Id(Field), Cs.Literal(" must not be null"));
            yield return Cs.If(CsEmit.IsNull(Cs.Id(Item)), Cs.Body(
                Cs.Var(Field, Cs.Id(Sink).Member("Path").Call(element)),
                Cs.Statement(Cs.Id(Sink).Member("Add")
                    .Call(Cs.Id(Field), Cs.Literal(ValidationKinds.Required.Code), text)),
                Stop()));
        }

        if (rule.Detached) yield break;
        yield return Cs.If(
            Bound(Cs.Id(Item), Held),
            Cs.Body(Entered(
                rule, Cs.Id(Held), Cs.Literal(rule.Wire), Cs.Binary(CsOperator.Add, Cs.Id(At), Cs.Literal(1)))));
    }

    private static CsStatement[] Indexing(ValidationRule rule, IEnumerable<CsStatement> each)
    {
        var size = rule.Args[1] == ValidTargets.ShapeArray ? "Length" : "Count";
        var element = new CsExpression(
            ExpressionKind.Index, "", new Values<CsExpression>(new[] { Cs.Id(Nested), Cs.Id(At) }));
        var more = Cs.Binary(CsOperator.LessThan, Cs.Id(At), Cs.Id(Nested).Member(size));
        var step = new Values<CsExpression>(new[] { Cs.PostIncrement(Cs.Id(At)) });
        var body = new[] { Cs.Var(Item, element) }.Concat(each).ToArray();
        return [Cs.For(Cs.ForVar(At, Cs.Literal(0)), more, step, Cs.Body(body))];
    }

    private static CsStatement[] Counting(IEnumerable<CsStatement> each) =>
    [
        Cs.Var(At, Cs.Literal(0)),
        Cs.ForEach(
            Item, Cs.Id(Nested),
            Cs.Body(each.Append(Cs.Statement(Cs.PostIncrement(Cs.Id(At)))).ToArray())),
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
            Cs.Body(Cs.Return(Answer(!rule.Pathless, Named(rule, "].")))));
    }

    private static CsExpression Answer(bool replaced, CsExpression path) =>
        replaced ? Cs.Id(Refusal).Member("Replace").Call(Hole(), path) : Cs.Id(Refusal);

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

    internal static CsExpression Prefixed(IReadOnlyList<TemplateSegment> segments, string wire) =>
        Joined(segments, Path(true, wire));

    // The text of a template with `field` in the place of each {Field}.
    internal static CsExpression Joined(IReadOnlyList<TemplateSegment> segments, CsExpression field) => segments
        .Select(segment => segment.Placeholder == TemplatePlaceholder.Field
            ? field
            : Cs.Literal(segment.Text))
        .DefaultIfEmpty(Cs.Literal(""))
        .Aggregate((left, right) => Cs.Binary(CsOperator.Add, left, right));

    internal static (string TypeFull, ValidationRule[] Rules)[] Acyclic(
        (string TypeFull, ValidationRule[] Rules)[] types)
    {
        var closing = new HashSet<(string, ValidationRule)>(
            ValidCycles.Find(types).Select(found => (found.Holder, found.Rule)));
        IEnumerable<ValidationRule> Kept(string name, ValidationRule rule)
        {
            if (!closing.Contains((name, rule))) return [rule];
            if (rule.RefusesNull) return [rule with { Detached = true }];
            return [];
        }
        return [.. types.Select(type => (type.TypeFull,
            Rules: type.Rules.SelectMany(rule => Kept(type.TypeFull, rule)).ToArray()))];
    }

    internal static HashSet<string> RestTypes((string TypeFull, ValidationRule[] Rules)[] types, bool list) =>
        Reaching(types, rule => ValidationEmit.NeedsRest(rule, list));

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
        (string TypeFull, ValidationRule[] Rules)[] types, bool list)
    {
        var reach = new Reach(RestTypes(types, list), PathTypes(types));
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
