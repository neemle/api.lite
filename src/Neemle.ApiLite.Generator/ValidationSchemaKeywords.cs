using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Neemle.ApiLite.Generator;

// The JSON Schema members that state the rules of one member (APIL-72 L20), as a comma-led run written after the
// member's "type", or "" when the rules state none. A pure function of the rule model: the OpenAPI document and the MCP
// argument schema read it, and publishExisting says whether the three keywords that change an already published
// document (format of [Email], minLength, maxLength) are written.
internal static class ValidationSchemaKeywords
{
    // ValidationPattern.MaxValueLength of the runtime, which the generator does not reference: [Pattern] refuses a longer
    // value, so the schema of a member with a pattern states it. A test holds the two to one number.
    internal const int PatternValueLimit = 1000;

    // A rule restated on an override is applied with the one it overrides, so both are stated: the first member of a
    // keyword stands beside the type and each further, differing one in allOf, so no object names a member twice.
    internal static string Render(IReadOnlyList<ValidationRule> rules, bool publishExisting, string openApiVersion)
    {
        var members = new StringBuilder();
        var further = new StringBuilder();
        foreach (var keyword in Keywords(rules, publishExisting, openApiVersion))
        {
            var first = true;
            foreach (var member in keyword.Distinct())
            {
                if (first) members.Append(',').Append(member);
                else further.Append(further.Length == 0 ? "{" : ",{").Append(member).Append('}');
                first = false;
            }
        }

        if (further.Length > 0) members.Append(",\"allOf\":[").Append(further).Append(']');
        return members.ToString();
    }

    // The keywords in the order they are written, each with what the rules say for it.
    private static IEnumerable<IEnumerable<string>> Keywords(
        IReadOnlyList<ValidationRule> rules, bool publishExisting, string openApiVersion)
    {
        var published = rules.Where(rule => publishExisting || !IsGated(rule.Kind)).ToList();
        yield return published.Where(rule => Format(rule.Kind) is not null).Select(rule =>
            Member(ValidationKinds.Email.SchemaKeyword!, McpEnvelopeSchema.Json(Format(rule.Kind)!)));
        yield return Of(published, ValidationKinds.OneOfKind).Where(rule => rule.Args.Count > 0).Select(rule =>
            Member(ValidationKinds.OneOf.SchemaKeyword!,
                "[" + string.Join(",", rule.Args.Select(McpEnvelopeSchema.Json)) + "]"));
        yield return Sizes(published, ValidationKinds.MinLength);
        yield return Longest(published);
        yield return Of(published, ValidationKinds.PatternKind).Where(rule => rule.Args.Count > 0).Select(rule =>
            Member(ValidationKinds.Pattern.SchemaKeyword!, McpEnvelopeSchema.Json(rule.Args[0])));
        yield return Bounds(published, ValidationKinds.Minimum, openApiVersion);
        yield return Bounds(published, ValidationKinds.Maximum, openApiVersion);
        yield return Sizes(published, ValidationKinds.MinItems);
        yield return Sizes(published, ValidationKinds.MaxItems);
    }

    private static bool IsGated(string kind) => kind is ValidationKinds.EmailKind
        or ValidationKinds.MinLengthKind or ValidationKinds.MaxLengthKind;

    private static string? Format(string kind) => kind switch
    {
        ValidationKinds.EmailKind => "email",
        ValidationKinds.UrlKind => "uri",
        _ => null,
    };

    private static IEnumerable<ValidationRule> Of(IEnumerable<ValidationRule> rules, string kind) =>
        rules.Where(rule => rule.Kind == kind);

    private static string Member(string keyword, string value) => "\"" + keyword + "\":" + value;

    // The bounds of a length or a count that a schema can state: a negative one is left out.
    private static IEnumerable<int> Counts(IEnumerable<ValidationRule> rules, string kind) => Of(rules, kind)
        .Select(rule => int.Parse(rule.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture))
        .Where(count => count >= 0);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<string> Sizes(IEnumerable<ValidationRule> rules, ValidationKind kind) =>
        Counts(rules, kind.Kind).Select(count => Member(kind.SchemaKeyword!, Number(count)));

    // maxLength is one member, the smallest length that applies.
    private static IEnumerable<string> Longest(IReadOnlyList<ValidationRule> rules)
    {
        var lengths = Counts(rules, ValidationKinds.MaxLengthKind).ToList();
        if (Of(rules, ValidationKinds.PatternKind).Any(rule => rule.Args.Count > 0)) lengths.Add(PatternValueLimit);
        return lengths.Count == 0
            ? []
            : [Member(ValidationKinds.MaxLength.SchemaKeyword!, Number(lengths.Min()))];
    }

    // A bound that is no number of JSON (NaN, an infinity) is left out.
    private static IEnumerable<string> Bounds(
        IEnumerable<ValidationRule> rules, ValidationKind kind, string openApiVersion) =>
        Of(rules, kind.Kind)
            .Where(rule => double.IsFinite(
                double.Parse(rule.Args[3], NumberStyles.Float, CultureInfo.InvariantCulture)))
            .Select(rule => kind.SchemaBound(
                openApiVersion, rule.Args[4].Length > 0 ? rule.Args[3] : rule.Args[3] + "0", rule.Args[4].Length > 0)!);
}
