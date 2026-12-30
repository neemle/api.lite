using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// A constraint of one keyword stated twice on a body member: by a validation attribute and by its [ApiParam].
// Equal is null where the [ApiParam] holds what no generator can read; Keyword then names those arguments.
internal sealed record ApiParamConflict(
    string Type, string Member, string Keyword, bool? Equal, ValidationGenerator.Place At);

// One source of truth per keyword: the validation attribute is what a body member is checked and published by, so
// nothing of the [ApiParam] is emitted there, and the build says whether the two agree. Pattern, MinItems, MaxItems and
// Single have no twin.
internal static class ValidationApiParamConflicts
{
    // The keywords of the [ApiParam] that a rule of the member states too, each with whether the two say the same (all
    // of its rules, where there are several), and whether any constraint of the [ApiParam] has no such rule.
    internal static (List<(string Keyword, bool Equal)> Twins, bool Untwinned) Compare(
        IPropertySymbol property, ApiParamDoc doc, IReadOnlyList<ValidationKind> kinds)
    {
        var rules = ValidationRules.Read(property, true, kinds);
        var twins = new List<(string Keyword, bool Equal)>();
        var untwinned = doc.Single;

        void Pair(bool declared, string keyword, Func<ValidationRule, bool> twin, Func<ValidationRule, bool> agrees)
        {
            if (!declared) return;
            var stated = rules.Where(twin).ToList();
            if (stated.Count == 0) untwinned = true;
            else twins.Add((keyword, stated.All(agrees)));
        }

        Func<ValidationRule, bool> Of(string kind) => rule => rule.Kind == kind;

        // A bound is compared with what the attribute was written with, which the rule's text no longer tells.
        bool Bounds(string kind, double declared) => ValidationRules.Applied(property, true, kinds)
            .Where(applied => applied.Kind.Kind == kind)
            .All(applied => Bound(applied.Attribute, declared));

        Pair(doc.Minimum is not null, "minimum", Of(ValidationKinds.MinimumKind),
            _ => Bounds(ValidationKinds.MinimumKind, doc.Minimum!.Value));
        Pair(doc.Maximum is not null, "maximum", Of(ValidationKinds.MaximumKind),
            _ => Bounds(ValidationKinds.MaximumKind, doc.Maximum!.Value));
        Pair(doc.MinLength is not null, "minLength", Of(ValidationKinds.MinLengthKind),
            rule => Length(rule, doc.MinLength));
        Pair(doc.MaxLength is not null, "maxLength", Of(ValidationKinds.MaxLengthKind),
            rule => Length(rule, doc.MaxLength));
        // A set as InSet reads it: ordinal, the values as written, their order and repeats aside.
        Pair(!doc.Values.IsDefaultOrEmpty || doc.ValuesFrom is not null, "values", Of(ValidationKinds.OneOfKind),
            rule => new HashSet<string>(doc.PublishedValues, StringComparer.Ordinal).SetEquals(rule.Args));
        Pair(doc.Format is not null, "format", rule => Format(rule.Kind) is not null,
            rule => Format(rule.Kind) == doc.Format);
        return (twins, untwinned);
    }

    private static bool Length(ValidationRule rule, int? declared) =>
        int.Parse(rule.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture) == declared;

    // Bounds are compared as numbers, so 5 is 5.0; an exclusive bound is never the inclusive one [ApiParam] states. A
    // long argument is compared exactly: a double that is an integer holds that integer, and no text or conversion of it
    // writes all of it. A double argument is compared as a double.
    private static bool Bound(AttributeData attribute, double declared)
    {
        if (NumericBounds.IsExclusive(attribute)) return false;
        var written = attribute.ConstructorArguments.FirstOrDefault().Value;
        return written is long whole
            ? Math.Floor(declared) == declared && !double.IsInfinity(declared) && new BigInteger(declared) == whole
            : Equals(written, declared);
    }

    private static string? Format(string kind) => kind switch
    {
        ValidationKinds.EmailKind => "email",
        ValidationKinds.UrlKind => "uri",
        _ => null,
    };
}
