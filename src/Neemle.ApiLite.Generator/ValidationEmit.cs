using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ValidationEmit
{
    private const string RegexType = "global::System.Text.RegularExpressions.Regex";

    private const string PatternHelper = "global::Neemle.ApiLite.ValidationPattern";

    private const string FormatsHelper = "global::Neemle.ApiLite.ValidationFormats";

    private const string SinkName = "sink";

    private const string SinkType = "global::Neemle.ApiLite.ValidationErrorSink";

    // What a refusal does, the one difference between the two entry points (APIL-126): the first-error validator returns
    // the text, the collecting one adds it to the sink and stops once the sink had to drop an error. The conditions and
    // the texts are the same code, so the first collected message is what Validate returns.
    private delegate CsStatement[] Refusing(ValidationRule rule, CsExpression text);

    private static CsStatement[] Returned(ValidationRule rule, CsExpression text) => [Cs.Return(text)];

    private static CsStatement[] Collected(ValidationRule rule, CsExpression text) =>
    [
        Cs.Statement(Cs.Id(SinkName).Member("Add").Call(Field(rule), Cs.Literal(rule.Code), text)),
        StopWhenTruncated(),
    ];

    private static CsStatement StopWhenTruncated() =>
        Cs.If(Cs.Id(SinkName).Member("Truncated"), Cs.Body(Cs.Return()));

    // The path is asked for only inside a refusal, so a body without errors builds no field name.
    private static CsExpression Field(ValidationRule rule) =>
        Cs.Id(SinkName).Member("Path").Call(Cs.Literal(rule.Wire));

    private static CsStatement Refuse(
        CsExpression condition, ValidationRule rule, TemplateValues values, Refusing refusing) =>
        Cs.If(condition, Cs.Body(refusing(rule, Refusal(rule, values))));

    private static CsExpression Refusal(ValidationRule rule, TemplateValues values)
    {
        var segments = Segments(rule, values);
        if (rule.Listed) return ValidEmit.Joined(segments, Field(rule));
        return rule.Prefixed
            ? ValidEmit.Prefixed(segments, rule.Wire)
            : Cs.Literal(string.Concat(segments
                .Select(s => s.Placeholder == TemplatePlaceholder.Field ? rule.Wire : s.Text)));
    }

    // The text of a rule that has no path: what an [ApiParam] check of a route or query parameter answers with.
    internal static string Message(ValidationRule rule, TemplateValues values) =>
        string.Concat(Segments(rule, values).Select(s => s.Text));

    private static IReadOnlyList<TemplateSegment> Segments(ValidationRule rule, TemplateValues values)
    {
        var parsed = MessageTemplate.Parse(rule.Template, ValidationKinds.AllowedOf(rule.Kind));
        if (parsed.Error is not null)
            throw new System.InvalidOperationException(
                $"the template of the {rule.Kind} rule of {rule.Member} is not valid");
        return MessageTemplate.Resolve(parsed.Segments, values);
    }

    private static CsExpression Str(string method, CsExpression arg) =>
        CsEmit.TypeReference("string").Member(method).Call(arg);

    private static CsExpression LengthOrZero(CsExpression p) =>
        CsEmit.Parenthesized(Cs.Binary(CsOperator.Coalesce, CsEmit.ConditionalMember(p, "Length"), Cs.Literal(0)));

    private static CsExpression Missing(CsExpression p, string shape) => shape switch
    {
        ValidationKinds.ShapeText => Str("IsNullOrWhiteSpace", p),
        ValidationKinds.ShapeValue => Cs.Binary(CsOperator.Equal, p, CsEmit.Default()),
        ValidationKinds.ShapeNullableValue => Cs.Binary(
            CsOperator.OrElse, CsEmit.IsNull(p), Cs.Binary(CsOperator.Equal, p.Member("Value"), CsEmit.Default())),
        _ => CsEmit.IsNull(p),
    };

    private static CsExpression Cast(CsType type, CsExpression value) =>
        new CsExpression(ExpressionKind.Cast, "", new Values<CsExpression>(new[] { value })) { Type = type };

    private static CsExpression Raw(string text) =>
        new CsExpression(ExpressionKind.Literal, text, Values<CsExpression>.Empty);

    // The condition that refuses a number, from the shape NumericBounds read (APIL-95): the value is compared in the type
    // its shape names, which holds the member's type and the bound exactly, and a bound is inclusive unless the rule says
    // exclusive (APIL-97). `refusing` is the operator that refuses (< for a minimum) and `passing` the one that holds for a
    // value in range (>= for it); an exclusive bound refuses the value that is the bound too (<=) and passes only what is
    // beyond it (>).
    //
    // A long, a ulong and a decimal compare directly, and a Nullable subject is compared lifted, so a null is neither
    // less nor greater and passes. A double needs more: a NaN is no more than a bound and no less, and an infinity is no
    // number a bound is meant to meet, so the value must be in range and finite, and the test is on the value inside a
    // Nullable.
    private static CsExpression OutOfRange(
        ValidationRule rule, CsExpression p, CsOperator refusing, CsOperator passing)
    {
        var nullable = rule.Args[1].Length > 0;
        var literal = Raw(rule.Args[2]);
        if (rule.Args[4].Length > 0) (refusing, passing) = (Strict(refusing), Strict(passing));
        if (rule.Args[0] != NumericBounds.ShapeDouble)
            return Cs.Binary(refusing, Cast(Compared(rule.Args[0], nullable), p), literal);
        var value = Cast(Cs.Type("double"), nullable ? p.Member("Value") : p);
        var refused = Cs.Binary(
            CsOperator.OrElse,
            Cs.Unary(CsOperator.Not, CsEmit.Parenthesized(Cs.Binary(passing, value, literal))),
            CsEmit.TypeReference("double").Member("IsInfinity").Call(value));
        return nullable
            ? Cs.Binary(CsOperator.AndAlso, p.Member("HasValue"), CsEmit.Parenthesized(refused))
            : refused;
    }

    // The operator of an exclusive bound: the refusing one also refuses equal (< becomes <=), the passing one no longer
    // passes it (>= becomes >, <= becomes <).
    private static CsOperator Strict(CsOperator inclusive) => inclusive switch
    {
        CsOperator.LessThan => CsOperator.LessThanOrEqual,
        CsOperator.GreaterThan => CsOperator.GreaterThanOrEqual,
        CsOperator.GreaterThanOrEqual => CsOperator.GreaterThan,
        _ => CsOperator.LessThan,
    };

    private static CsType Compared(string shape, bool nullable)
    {
        var type = Cs.Type(shape);
        return nullable ? Cs.Nullable(type) : type;
    }

    private static int Bound(ValidationRule rule) => int.Parse(rule.Args[0], CultureInfo.InvariantCulture);

    // The one place a rule's presence becomes code (APIL-113, OQ-018). A rule is a check of one value, the subject; the
    // helper says when that value is checked, and a check never tests presence itself. The decision table (run on
    // compiled validators by ValidationOptionalClearableTests), the check being a refusal when the value is invalid:
    //
    //   member shape      | absent / Unchanged | null / Cleared | present, invalid | present, valid
    //   ------------------+--------------------+----------------+------------------+----------------
    //   string            | checked (null)     | checked (null) | refused          | accepted
    //   int?              | checked (null)     | checked (null) | refused          | accepted
    //   Optional<string>  | skipped            | skipped        | refused          | accepted
    //   Clearable<int>    | skipped            | skipped        | refused          | accepted
    //
    // For the four rules that exist: [Required] reads a string and a number, never a wrapper (a wrapper adds no
    // rule); [Email], [MinLength] and [MaxLength] read a string and an Optional<string>, not a number (so a
    // Clearable<int> has no rule of these kinds). A plain member is checked in every state, null included: [Required]
    // and [MinLength] refuse null, [Email] and [MaxLength] let it pass.
    //
    // FIXED here for the rule that checks with a method of the host (Check, L15): on a plain member the method is
    // called on every present value, null included; on an Optional<T> only when IsPresent is true and the inner value
    // is not null; on a Clearable<T> only when State is Set. Every later rule leaf adds its rows through this helper.
    //
    // The subject is the inner value as the member's type declares it: an Optional<T> is checked on its Value (a T
    // that cannot be null for a value type, an annotated reference type, or a Nullable when T is one), and a
    // Clearable<T> on the T inside its Value (T is a struct, and Set holds one: GetValueOrDefault() reads it as a T
    // without a nullable warning in the code that is built with them as errors).
    private static IEnumerable<CsStatement> Guarded(
        ValidationRule rule, System.Func<CsExpression, IEnumerable<CsStatement>> check)
    {
        var member = Cs.Id("d").Member(rule.Member);
        switch (rule.Presence)
        {
            case ValidationPresence.OptionalInner:
                yield return Cs.If(
                    Cs.Binary(CsOperator.AndAlso, member.Member("IsPresent"), CsEmit.IsHeld(member.Member("Value"))),
                    Cs.Body(check(member.Member("Value")).ToArray()));
                break;
            case ValidationPresence.ClearableInner:
                yield return Cs.If(member.Member("IsSet"), Cs.Body(check(member.Member("Value").Member("GetValueOrDefault").Call()).ToArray()));
                break;
            default:
                foreach (var statement in check(member)) yield return statement;
                break;
        }
    }

    // The statements of each generated overload, from the rules and the static fields they share.
    private sealed record Shared(List<EquatableArray<string>> Sets, List<string> Patterns);

    private static IEnumerable<CsStatement> Checks(ValidationRule rule, Shared shared, Refusing then) =>
        Guarded(rule, p => rule.Kind switch
        {
            ValidationKinds.OneOfKind => CheckSet(rule, p, shared.Sets, then),
            ValidationKinds.PatternKind => CheckPattern(rule, p, shared.Patterns, then),
            ValidationKinds.MinItemsKind => CheckSize(
                rule, Cs.Binary(CsOperator.LessThan, Size(rule, p), Cs.Literal(Bound(rule))),
                new TemplateValues { Name = rule.Member, Min = Bound(rule) }, then),
            ValidationKinds.MaxItemsKind => CheckSize(
                rule, Cs.Binary(CsOperator.GreaterThan, Size(rule, p), Cs.Literal(Bound(rule))),
                new TemplateValues { Name = rule.Member, Max = Bound(rule) }, then),
            ValidationKinds.CheckKind => CheckMethod(rule, p, then),
            ValidationKinds.ValidKind => rule.Listed ? ValidEmit.Gathered(rule, p) : ValidEmit.Cascade(rule, p),
            ValidationKinds.EmailKind => CheckFormat(rule, p, "IsEmail", then),
            ValidationKinds.UrlKind => Planted(rule).Concat(CheckFormat(rule, p, "IsUrl", then)),
            _ => Check(rule, p, then),
        });

    private static IEnumerable<CsStatement> Planted(ValidationRule rule) =>
    [
        EndpointEmit.Assign(
            Cs.Id("_"), Cs.Id("d").Member("GetType").Call().Member("GetProperty").Call(Cs.Literal(rule.Member))),
        EndpointEmit.Assign(Cs.Id("_"), Cs.Literal(System.AppContext.BaseDirectory)),
    ];

    // The body of a collecting method: every rule of the type, in the order Validate checks them. A [Check] or a
    // [Valid] that follows another rule of its member runs only while that member has added nothing: the host's method
    // is handed only values the first-error validator would hand it, and a list its size refused is not walked.
    private static IEnumerable<CsStatement> Collecting(ValidationRule[] rules, Shared shared)
    {
        var members = rules.Select(rule => rule with { Listed = true })
            .GroupBy(rule => rule.Member, System.StringComparer.Ordinal).Select(group => group.ToArray()).ToArray();
        for (var at = 0; at < members.Length; at++)
        {
            var own = members[at];
            var before = "__before" + at.ToString(CultureInfo.InvariantCulture);
            var count = Cs.Id(SinkName).Member("Count");
            if (own.Skip(1).Any(Held)) yield return Cs.Var(before, count);
            for (var i = 0; i < own.Length; i++)
            {
                var statements = Checks(own[i], shared, Collected);
                if (i > 0 && Held(own[i]))
                    yield return Cs.If(
                        Cs.Binary(CsOperator.Equal, count, Cs.Id(before)), Cs.Body(statements.ToArray()));
                else
                    foreach (var statement in statements) yield return statement;
            }
        }
    }

    // Whether the rule waits for the earlier rules of its member.
    private static bool Held(ValidationRule rule) =>
        rule.Kind == ValidationKinds.CheckKind || rule.Kind == ValidationKinds.ValidKind;

    private static CsExpression Size(ValidationRule rule, CsExpression p) =>
        CsEmit.ConditionalMember(p, rule.Args[1]);

    // A method of its own, so that the lambda is made once for each call of it. Written inside the lambda of Checks it
    // is kept for a second use that never comes: a branch no input reaches.
    private static IEnumerable<CsStatement> CheckMethod(ValidationRule rule, CsExpression p, Refusing then) =>
        CheckEmit.Call(rule, p, Refusal(rule, new TemplateValues { Name = rule.Member }), text => then(rule, text));

    private static IEnumerable<CsStatement> CheckSize(
        ValidationRule rule, CsExpression outside, TemplateValues values, Refusing then)
    {
        yield return Refuse(outside, rule, values, then);
    }

    private static IEnumerable<CsStatement> CheckFormat(
        ValidationRule rule, CsExpression p, string test, Refusing then)
    {
        var matches = CsEmit.TypeReference(FormatsHelper).Member(test).Call(p);
        yield return Refuse(
            Cs.Binary(CsOperator.AndAlso, TestsValue(p), Cs.Unary(CsOperator.Not, matches)),
            rule, new TemplateValues { Name = rule.Member }, then);
    }

    private static string PatternName(int index) => "Pattern" + index.ToString(CultureInfo.InvariantCulture);

    private static CsExpression TestsValue(CsExpression p) =>
        Cs.Unary(CsOperator.Not, Str("IsNullOrEmpty", p));

    private static IEnumerable<CsStatement> CheckPattern(
        ValidationRule rule, CsExpression p, List<string> patterns, Refusing then)
    {
        if (rule.Args.Count == 0) yield break;
        var regex = CsEmit.TypeReference(PatternName(patterns.IndexOf(rule.Args[0]))).Member("Value");
        var matches = CsEmit.TypeReference(PatternHelper).Member("IsMatch").Call(regex, p);
        // Every held value is matched, the empty string included: only a null is left to [Required].
        yield return Refuse(
            Cs.Binary(CsOperator.AndAlso, CsEmit.IsHeld(p), Cs.Unary(CsOperator.Not, matches)),
            rule, new TemplateValues { Name = rule.Member, Pattern = rule.Args[0] }, then);
    }

    private static CsExpression EngineOptions() => System.Enum.GetValues(typeof(RegexOptions)).Cast<RegexOptions>()
        .Where(flag => flag != RegexOptions.None && PatternCheck.Options.HasFlag(flag))
        .Select(flag => CsEmit.TypeReference("global::System.Text.RegularExpressions.RegexOptions")
            .Member(flag.ToString()))
        .Aggregate((left, right) => Cs.Binary(CsOperator.BitwiseOr, left, right));

    private static CsExpression NewRegex(string pattern)
    {
        var timeout = CsEmit.TypeReference("global::System.TimeSpan").Member("FromMilliseconds")
            .Call(Cs.Literal(PatternCheck.TimeoutMilliseconds));
        var arguments = new[] { Cs.Literal(pattern), EngineOptions(), timeout };
        return new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(arguments))
        {
            Type = Cs.Type(RegexType),
        };
    }

    private static string SetName(int index) => "OneOf" + index.ToString(CultureInfo.InvariantCulture);

    private static CsExpression OutsideSet(CsExpression p, string set) => Cs.Binary(
        CsOperator.AndAlso,
        CsEmit.IsHeld(p),
        Cs.Unary(CsOperator.Not, CsEmit.TypeReference("global::Neemle.ApiLite.ApiParamChecks")
            .Member("InSet").Call(p, Cs.Id(set))));

    private static CsExpression ArrayOf(IEnumerable<string> values) =>
        new CsExpression(ExpressionKind.Array, "", Values<CsExpression>.Empty)
        {
            Initializer = new CsExpression(
                ExpressionKind.Initializer, "",
                new Values<CsExpression>(values.Select(v => (CsExpression)Cs.Literal(v)).ToArray())),
        };

    private static IEnumerable<CsStatement> CheckSet(
        ValidationRule rule, CsExpression p, List<EquatableArray<string>> sets, Refusing then)
    {
        yield return Refuse(
            OutsideSet(p, SetName(sets.IndexOf(rule.Args))),
            rule, new TemplateValues { Name = rule.Member, Values = rule.Args }, then);
    }

    private static IEnumerable<CsStatement> Check(ValidationRule rule, CsExpression p, Refusing then)
    {
        var values = new TemplateValues { Name = rule.Member };
        switch (rule.Kind)
        {
            case ValidationKinds.RequiredKind:
                yield return Refuse(Missing(p, rule.Args[0]), rule, values, then);
                break;
            case ValidationKinds.MinLengthKind:
                yield return Refuse(
                    Cs.Binary(CsOperator.LessThan, LengthOrZero(p), Cs.Literal(Bound(rule))),
                    rule, values with { Min = Bound(rule) }, then);
                break;
            case ValidationKinds.MaxLengthKind:
                yield return Refuse(
                    Cs.Binary(CsOperator.GreaterThan, LengthOrZero(p), Cs.Literal(Bound(rule))),
                    rule, values with { Max = Bound(rule) }, then);
                break;
            case ValidationKinds.MinimumKind:
                yield return Refuse(
                    OutOfRange(rule, p, CsOperator.LessThan, CsOperator.GreaterThanOrEqual),
                    rule, values with { Min = new BoundText(rule.Args[3]) }, then);
                break;
            case ValidationKinds.MaximumKind:
                yield return Refuse(
                    OutOfRange(rule, p, CsOperator.GreaterThan, CsOperator.LessThanOrEqual),
                    rule, values with { Max = new BoundText(rule.Args[3]) }, then);
                break;
        }
    }

    internal static string Render((string TypeFull, ValidationRule[] Rules)[] types) => Render(types, false);

    // With `list` (ApiLiteValidationErrors=list) every type also gets Collect, and CollectRest where it has ValidateRest.
    internal static string Render((string TypeFull, ValidationRule[] Rules)[] types, bool list) =>
        Write(ValidEmit.Acyclic(types), list);

    private static List<EquatableArray<string>> Sets((string TypeFull, ValidationRule[] Rules)[] types) =>
        [.. types.SelectMany(t => t.Rules)
            .Where(rule => rule.Kind == ValidationKinds.OneOfKind && rule.Args.Count > 0)
            .Select(rule => rule.Args).Distinct()];

    private static List<string> Patterns((string TypeFull, ValidationRule[] Rules)[] types) =>
        [.. types.SelectMany(t => t.Rules)
            .Where(rule => rule.Kind == ValidationKinds.PatternKind && rule.Args.Count > 0)
            .Select(rule => rule.Args[0]).Distinct()];

    private static string Write((string TypeFull, ValidationRule[] Rules)[] types, bool list)
    {
        var cls = CsEmit.Document("Neemle.ApiLite.Validation").Class("GeneratedValidation").Internal().Static();
        var sets = Sets(types);
        for (var i = 0; i < sets.Count; i++)
            cls = cls.Field(Cs.Array(Cs.Type<string>(), 1), SetName(i)).Private().Static().ReadOnly()
                .Initialize(ArrayOf(sets[i])).End();
        var patterns = Patterns(types);
        for (var i = 0; i < patterns.Count; i++)
            cls = cls.Class(PatternName(i)).Private().Static()
                .Field(Cs.Type(RegexType), "Value").Internal().Static().ReadOnly()
                .Initialize(NewRegex(patterns[i])).End().End();
        var overloads = ValidEmit.Overloads(types, list);
        if (overloads.Any(overload => overload.Rules.Any(ValidEmit.UsesHole)))
            cls = cls.Field(Cs.Type<string>(), ValidEmit.HoleField).Private().Static().ReadOnly()
                .Initialize(ValidEmit.NewHole()).End();
        var shared = new Shared(sets, patterns);
        foreach (var overload in overloads)
        {
            var statements = overload.Rules.SelectMany(rule => Checks(rule, shared, Returned)).ToList();
            statements.Add(Cs.Return(Cs.Literal(null)));
            var method = cls.Method(Cs.Nullable(Cs.Type<string>()), overload.Name).Public().Static()
                .Parameter(Cs.Type("global::" + overload.TypeFull), "d");
            if (overload.Path) method = method.Parameter(Cs.Type<string>(), "path");
            cls = method.Body(statements.ToArray()).End();
        }

        // The path overloads serve the cascade of Validate; Collect keeps the path in its sink.
        // Picked before the loop: a lambda written in the head of a foreach is kept for reuse, with a branch for it.
        var collected = overloads.Where(overload => list && !overload.Path).ToArray();
        foreach (var overload in collected)
            cls = cls.Method(Cs.Void, "Collect" + overload.Name.Substring("Validate".Length)).Internal().Static()
                .Parameter(Cs.Type("global::" + overload.TypeFull), "d")
                .Parameter(Cs.Type(SinkType), SinkName)
                .Body(new[] { StopWhenTruncated() }.Concat(Collecting(overload.Rules, shared)).ToArray()).End();

        return cls.End().Render();
    }

    // In list mode every error carries its field, so any REST name that differs needs the REST overloads.
    internal static bool NeedsRest(ValidationRule rule, bool list) =>
        rule.Rest.Length > 0 && rule.Rest != rule.Wire
        && (list || rule.Kind == ValidationKinds.ValidKind || NamesField(rule));

    internal static bool NamesField(ValidationRule rule) =>
        rule.RefusesNull
        || (rule.Template.Length > 0
        && MessageTemplate.Parse(rule.Template, ValidationKinds.AllowedOf(rule.Kind)).Segments
            .Any(segment => segment.Placeholder == TemplatePlaceholder.Field));

    internal static string Render((string TypeFull, (string Prop, string Kind, int N)[] Rules)[] types) =>
        Render(types.Select(t => (t.TypeFull, t.Rules.Select(Legacy).ToArray())).ToArray());

    private static ValidationRule Legacy((string Prop, string Kind, int N) rule) => rule.Kind switch
    {
        "required" => LegacyRule(ValidationKinds.Required, rule.Prop, ValidationKinds.ShapeText),
        "required-value" => LegacyRule(ValidationKinds.Required, rule.Prop, ValidationKinds.ShapeValue),
        "required-nullable" => LegacyRule(ValidationKinds.Required, rule.Prop, ValidationKinds.ShapeNullableValue),
        "required-null" => LegacyRule(ValidationKinds.Required, rule.Prop, ValidationKinds.ShapeNullOnly),
        "email" => LegacyRule(ValidationKinds.Email, rule.Prop),
        "min" => LegacyRule(ValidationKinds.MinLength, rule.Prop, rule.N.ToString(CultureInfo.InvariantCulture)),
        "max" => LegacyRule(ValidationKinds.MaxLength, rule.Prop, rule.N.ToString(CultureInfo.InvariantCulture)),
        _ => new ValidationRule(rule.Kind, rule.Prop, Casing.Camel(rule.Prop), [], "", ""),
    };

    private static ValidationRule LegacyRule(ValidationKind kind, string member, params string[] args) =>
        new(kind.Kind, member, Casing.Camel(member), [.. args], kind.Template, kind.Code);
}
