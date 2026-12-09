using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ValidationEmit
{
    private const TemplatePlaceholder Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Min
        | TemplatePlaceholder.Max;

    private static CsStatement Refuse(CsExpression condition, ValidationRule rule, TemplateValues values) =>
        Cs.If(condition, Cs.Body(Cs.Return(Cs.Literal(Message(rule, values)))));

    private static string Message(ValidationRule rule, TemplateValues values)
    {
        var parsed = MessageTemplate.Parse(rule.Template, Allowed);
        if (parsed.Error is not null)
            throw new System.InvalidOperationException(
                $"the template of the {rule.Kind} rule of {rule.Member} is not valid");
        return string.Concat(MessageTemplate.Resolve(parsed.Segments, values).Select(s => s.Text));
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

    private static CsExpression NotAnEmail(CsExpression p) => Cs.Binary(
        CsOperator.AndAlso,
        Cs.Unary(CsOperator.Not, Str("IsNullOrEmpty", p)),
        Cs.Unary(CsOperator.Not, p.Member("Contains").Call(Cs.Literal('@'))));

    private static int Bound(ValidationRule rule) => int.Parse(rule.Args[0], CultureInfo.InvariantCulture);

    private static IEnumerable<CsStatement> Checks(ValidationRule rule)
    {
        var p = Cs.Id("d").Member(rule.Member);
        var values = new TemplateValues { Name = rule.Member };
        switch (rule.Kind)
        {
            case ValidationKinds.RequiredKind:
                yield return Refuse(Missing(p, rule.Args[0]), rule, values);
                break;
            case ValidationKinds.EmailKind:
                yield return Refuse(NotAnEmail(p), rule, values);
                break;
            case ValidationKinds.MinLengthKind:
                yield return Refuse(
                    Cs.Binary(CsOperator.LessThan, LengthOrZero(p), Cs.Literal(Bound(rule))),
                    rule, values with { Min = Bound(rule) });
                break;
            case ValidationKinds.MaxLengthKind:
                yield return Refuse(
                    Cs.Binary(CsOperator.GreaterThan, LengthOrZero(p), Cs.Literal(Bound(rule))),
                    rule, values with { Max = Bound(rule) });
                break;
        }
    }

    internal static string Render((string TypeFull, ValidationRule[] Rules)[] types)
    {
        var cls = CsEmit.Document("Neemle.ApiLite.Validation").Class("GeneratedValidation").Internal().Static();
        foreach (var t in types)
        {
            var statements = t.Rules.SelectMany(Checks).ToList();
            statements.Add(Cs.Return(Cs.Literal(null)));
            cls = cls.Method(Cs.Nullable(Cs.Type<string>()), "Validate").Public().Static()
                .Parameter(Cs.Type("global::" + t.TypeFull), "d").Body(statements.ToArray()).End();
        }

        return cls.End().Render();
    }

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
