using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ValidationKinds
{
    internal const string ShapeText = "text";
    internal const string ShapeValue = "value";
    internal const string ShapeNullableValue = "nullableValue";
    internal const string ShapeNullOnly = "nullOnly";

    internal const string RequiredKind = "required";
    internal const string EmailKind = "email";
    internal const string MinLengthKind = "minLength";
    internal const string MaxLengthKind = "maxLength";
    internal const string MinimumKind = "minimum";
    internal const string MaximumKind = "maximum";
    internal const string OneOfKind = "oneOf";
    internal const string PatternKind = "pattern";
    internal const string MinItemsKind = "minItems";
    internal const string MaxItemsKind = "maxItems";
    internal const string CheckKind = "check";
    internal const string ValidKind = "valid";
    internal const string UrlKind = "url";

    private const string Namespace = "Neemle.ApiLite.Validation.";

    // How far the published keyword states what the validator checks: the same, nearly, or not at all.
    private const string Exact = "exact";
    private const string Approximate = "approximate";
    private const string Unpublished = "none";

    private const TemplatePlaceholder Unlisted = TemplatePlaceholder.Name | TemplatePlaceholder.Field;

    internal static readonly ValidationKind Required = new(
        Namespace + "RequiredAttribute", RequiredKind, "required", "{Name} is required", false,
        type => RequiredShape(type) is not null, (type, _) => [RequiredShape(type)!])
    {
        // [Required] on an Optional<T> or a Clearable<T> adds no rule, as before OQ-018 (APIL-113): absent is what the
        // wrapper is for.
        SeesInner = false,
        SchemaFidelity = Approximate,
    };

    internal static readonly ValidationKind RequiredItems = Required with
    {
        Accepts = ItemCounts.Accepts,
        ArgsOf = (_, _) => [ShapeNullOnly],
    };

    internal static readonly ValidationKind Email = new(
        Namespace + "EmailAttribute", EmailKind, "email", "{Name} must be a valid email", false,
        IsString, (_, _) => [])
    {
        SchemaKeyword = "format",
        SchemaFidelity = Approximate,
    };

    internal static readonly ValidationKind MinLength = new(
        Namespace + "MinLengthAttribute", MinLengthKind, "minLength", "{Name} must be at least {Min} characters",
        false, IsString, (_, attribute) => [Bound(attribute)])
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Min,
        SchemaKeyword = "minLength",
        SchemaFidelity = Approximate,
    };

    internal static readonly ValidationKind MaxLength = new(
        Namespace + "MaxLengthAttribute", MaxLengthKind, "maxLength", "{Name} must be at most {Max} characters",
        false, IsString, (_, attribute) => [Bound(attribute)])
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Max,
        SchemaKeyword = "maxLength",
        SchemaFidelity = Approximate,
    };

    // The first strict kinds (APIL-95): a number, and the nullable of one. The bounds are inclusive, or exclusive when the
    // attribute says so (APIL-97), and read in the member's own type (NumericBounds); ValidationSchemaKeywords renders
    // the schema keywords, which no document publishes yet.
    internal static readonly ValidationKind Minimum = new(
        Namespace + "MinimumAttribute", MinimumKind, "minimum", "{Name} must be at least {Min}", true,
        NumericBounds.Accepts, NumericBounds.Args)
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Min,
        AcceptedTypes = NumericBounds.AcceptedTypes,
        SchemaKeyword = "minimum",
        SchemaFidelity = Approximate,
        ExclusiveSchemaKeyword = "exclusiveMinimum",
        ExclusiveTemplate = "{Name} must be greater than {Min}",
        BoundProblem = NumericBounds.Problem,
        ReportOnly = true,
    };

    internal static readonly ValidationKind Maximum = new(
        Namespace + "MaximumAttribute", MaximumKind, "maximum", "{Name} must be at most {Max}", true,
        NumericBounds.Accepts, NumericBounds.Args)
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Max,
        AcceptedTypes = NumericBounds.AcceptedTypes,
        SchemaKeyword = "maximum",
        SchemaFidelity = Approximate,
        ExclusiveSchemaKeyword = "exclusiveMaximum",
        ExclusiveTemplate = "{Name} must be less than {Max}",
        BoundProblem = NumericBounds.Problem,
        Pair = (Minimum, NumericBounds.Contradiction),
        ReportOnly = true,
    };

    internal static readonly ValidationKind OneOf = new(
        Namespace + "OneOfAttribute", OneOfKind, "oneOf", "{Name} must be one of: {Values}", true,
        IsString, (_, attribute) => OneOfSet.Values(attribute))
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Values,
        AcceptedTypes = "string",
        SchemaKeyword = "enum",
        SchemaFidelity = Exact,
        BoundProblem = (_, attribute) => OneOfSet.Problem(attribute),
    };

    internal static readonly ValidationKind Pattern = new(
        Namespace + "PatternAttribute", PatternKind, "pattern", "{Name} is not in the expected format", true,
        IsString, (_, attribute) => [PatternText(attribute)!])
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Pattern,
        AcceptedTypes = "string",
        SchemaKeyword = "pattern",
        SchemaFidelity = Approximate,
        BoundProblem = (_, attribute) =>
            PatternCheck.TryBuild(PatternText(attribute), out var reason) ? null : reason,
    };

    internal static readonly ValidationKind MinItems = new(
        Namespace + "MinItemsAttribute", MinItemsKind, "minItems", "{Name} must have at least {Min} items", true,
        ItemCounts.Accepts, ItemCounts.Args)
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Min,
        AcceptedTypes = ItemCounts.AcceptedTypes,
        SchemaKeyword = "minItems",
        SchemaFidelity = Exact,
        BoundProblem = (_, attribute) => ItemCounts.Problem(attribute),
    };

    internal static readonly ValidationKind MaxItems = new(
        Namespace + "MaxItemsAttribute", MaxItemsKind, "maxItems", "{Name} must have at most {Max} items", true,
        ItemCounts.Accepts, ItemCounts.Args)
    {
        Allowed = TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Max,
        AcceptedTypes = ItemCounts.AcceptedTypes,
        SchemaKeyword = "maxItems",
        SchemaFidelity = Exact,
        BoundProblem = (_, attribute) => ItemCounts.Problem(attribute),
        Pair = (MinItems, (_, minimum, maximum) => ItemCounts.Contradiction(minimum, maximum)),
    };

    internal static readonly ValidationKind Check = new(
        Namespace + "CheckAttribute", CheckKind, "check", "{Name} is not valid", true, _ => true, null)
    {
        AcceptedTypes = "a member of any type",
        SchemaFidelity = Unpublished,
        PreferInner = true,
        Resolve = CheckMethods.Resolve,
    };

    internal static readonly ValidationKind Valid = new(
        Namespace + "ValidAttribute", ValidKind, "", "", true, ValidTargets.Accepts, null)
    {
        AcceptedTypes = ValidTargets.Accepted,
        SchemaFidelity = Unpublished,
        Resolve = ValidTargets.Resolve,
    };

    internal static readonly ValidationKind Url = new(
        Namespace + "UrlAttribute", UrlKind, "url", "{Name} must be a valid URL", true,
        IsString, (_, _) => [])
    {
        AcceptedTypes = "string",
        SchemaKeyword = "format",
        SchemaFidelity = Approximate,
    };

    internal static readonly IReadOnlyList<ValidationKind> All =
    [
        Required, Email, MinLength, MaxLength, Minimum, Maximum, OneOf, Pattern, MinItems, MaxItems, Check, Valid, Url,
    ];

    internal static readonly IReadOnlyList<ValidationKind> Paired = [.. All.Where(kind => kind.Pair is not null)];

    // The class of a kind the registry holds, null for any other.
    internal static string? Fidelity(string kind) => All.SingleOrDefault(entry => entry.Kind == kind)?.SchemaFidelity;

    internal static bool IsSizeKind(string kind) => kind == MinItemsKind || kind == MaxItemsKind;

    internal static bool IsSizeAttribute(string? metadataName) =>
        All.Any(kind => kind.MetadataName == metadataName && IsSizeKind(kind.Kind));

    internal static TemplatePlaceholder AllowedOf(string kind) =>
        All.SingleOrDefault(entry => entry.Kind == kind)?.Allowed ?? Unlisted;

    internal static bool IsValidationAttribute(INamedTypeSymbol? type) =>
        All.Any(kind => kind.MetadataName == AttributeNames.DisplayName(type));

    private static bool IsString(ITypeSymbol type) => type.SpecialType == SpecialType.System_String;

    private static string Bound(AttributeData attribute) =>
        ValidationKind.IntArgument(attribute).ToString(CultureInfo.InvariantCulture);

    private static string? PatternText(AttributeData attribute) =>
        attribute.ConstructorArguments.FirstOrDefault() is { Kind: TypedConstantKind.Primitive, Value: string text }
            ? text
            : null;

    private static string? RequiredShape(ITypeSymbol type)
    {
        if (IsString(type)) return ShapeText;
        var inner = type is INamedTypeSymbol { IsGenericType: true } named
            && named.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T ? named.TypeArguments[0] : null;
        if (inner is null) return DefaultIsAbsent(type) ? ShapeValue : null;
        if (DefaultIsAbsent(inner)) return ShapeNullableValue;
        return DefaultIsPresent(inner) ? ShapeNullOnly : null;
    }

    private static bool DefaultIsPresent(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum
        || type.SpecialType == SpecialType.System_Boolean
        || type.ToDisplayString() == "System.DateOnly";

    private static bool DefaultIsAbsent(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Enum) return false;
        if (type.ToDisplayString() is "System.Guid" or "System.DateTime" or "System.DateTimeOffset") return true;
        return type.SpecialType is SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64
            or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64
            or SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;
    }
}
