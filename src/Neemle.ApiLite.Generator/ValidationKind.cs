using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ValidationKind(
    string MetadataName,
    string Kind,
    string Code,
    string Template,
    bool Strict,
    Func<ITypeSymbol, bool> Accepts,
    Func<ITypeSymbol, AttributeData, EquatableArray<string>>? ArgsOf)
{
    internal const string ErrorMessageName = "ErrorMessage";
    internal const string CodeName = "Code";

    internal TemplatePlaceholder Allowed { get; init; } = TemplatePlaceholder.Name | TemplatePlaceholder.Field;

    // What a strict kind takes, in words, for the diagnostic that refuses it a member of another type (APILITE042). A
    // kind that is not strict never refuses a type, so it needs none.
    internal string AcceptedTypes { get; init; } = "";

    // The JSON Schema keyword the rule is published as, or null for a rule that has none (APIL-95). Registered here,
    // rendered by ValidationSchemaKeywords, and published by no document yet.
    internal string? SchemaKeyword { get; init; }

    // The default text of the rule when the attribute is written with Exclusive = true (APIL-97), or null for a kind that
    // has no exclusive form. An ErrorMessage still overrides it.
    internal string? ExclusiveTemplate { get; init; }

    // The JSON Schema keyword that marks the bound exclusive (APIL-97), or null for a rule that has none. Registered here
    // and published by nothing yet (L20), like SchemaKeyword.
    internal string? ExclusiveSchemaKeyword { get; init; }

    // The members of the schema that state the bound, in the form of the OpenAPI version the document is written in, as
    // JSON members without braces (APIL-97): "minimum":5 for an inclusive bound, and for an exclusive one the boolean
    // flag next to it in 3.0 ("minimum":5,"exclusiveMinimum":true) or the number in its place in 3.1
    // ("exclusiveMinimum":5). Null for a kind with no exclusive keyword. A pure function: the library emits 3.0.3, and the
    // schema leaf (L20) is what publishes it.
    internal string? SchemaBound(string openApiVersion, string bound, bool exclusive)
    {
        if (ExclusiveSchemaKeyword is null) return null;
        var inclusive = $"\"{SchemaKeyword}\":{bound}";
        if (!exclusive) return inclusive;
        return openApiVersion.StartsWith("3.0", StringComparison.Ordinal)
            ? $"{inclusive},\"{ExclusiveSchemaKeyword}\":true"
            : $"\"{ExclusiveSchemaKeyword}\":{bound}";
    }

    internal string? SchemaFidelity { get; init; }

    internal bool ReportOnly { get; init; }

    internal static int IntArgument(AttributeData attribute) =>
        attribute.ConstructorArguments is [{ Kind: TypedConstantKind.Primitive, Value: int value }, ..] ? value : 0;

    internal (ValidationKind Lower, Func<ITypeSymbol, AttributeData, AttributeData, string?> Contradiction)? Pair
    {
        get;
        init;
    }

    // What is wrong with the bound the attribute was written with, for a member of this type, or null when nothing is
    // (APIL-95, AC9): a kind with a bound that a member's type cannot be compared with is refused the way a type it does
    // not take is (APILITE042), the reason in the place of the accepted types.
    internal Func<ITypeSymbol, AttributeData, string?>? BoundProblem { get; init; }

    // Whether the kind reads the value inside an Optional<T> or a Clearable<T> as it reads the member of that type
    // (APIL-113, OQ-018): every kind but [Required], which on a wrapper is a meaningless combination and adds no rule.
    internal bool SeesInner { get; init; } = true;

    // Whether the attribute is read on a member of this type. A kind that is not strict asks Accepts about the member's
    // own type only. A strict kind also takes a member of Nullable<T> when it takes T: an absent value is no value to
    // check, so a bound on a number reads the same on `int` and on `int?`. A kind that sees through a wrapper takes a
    // member of Optional<T> or Clearable<T> when it takes T (itself a Nullable's argument for a strict kind): the
    // wrapper's value is checked when it holds one, so the same bound reads the same on `int` and `Optional<int>`.
    internal bool Takes(ITypeSymbol type) => TakesBare(type) || Inner(type) is not null;

    private bool TakesBare(ITypeSymbol type) =>
        Accepts(type) || (Strict && type is INamedTypeSymbol
        {
            IsGenericType: true, ConstructedFrom.SpecialType: SpecialType.System_Nullable_T,
        } nullable && Accepts(nullable.TypeArguments[0]));

    // The wrapper the member is, and the type inside it, when the kind reads the member through it: not for a type the
    // kind takes as it is, and one level only (an Optional<Optional<T>> holds no T the rule can reach).
    private (ValidationPresence Presence, ITypeSymbol Type)? Inner(ITypeSymbol type) =>
        SeesInner && Wrapped(type) is { } wrapped && TakesBare(wrapped.Type) ? wrapped : null;

    internal const string OptionalType = "Neemle.ApiLite.Optional<T>";
    internal const string ClearableType = "Neemle.ApiLite.Clearable<T>";

    // Optional<T> and Clearable<T> of Neemle.ApiLite, and the type argument: a type of the same name from another
    // namespace is no wrapper.
    internal static (ValidationPresence Presence, ITypeSymbol Type)? Wrapped(ITypeSymbol type) =>
        type is INamedTypeSymbol named ? named.ConstructedFrom.ToDisplayString() switch
        {
            OptionalType => (ValidationPresence.OptionalInner, named.TypeArguments[0]),
            ClearableType => (ValidationPresence.ClearableInner, named.TypeArguments[0]),
            _ => null,
        } : null;

    internal ValidationRule Rule(IPropertySymbol property, ValidationSite site) => new(
        Kind, property.Name, Casing.Camel(property.Name),
        Resolve is { } resolve ? resolve(site).Args : ArgsOf!(site.Type, site.Attribute),
        Named(site.Attribute, ErrorMessageName) ?? TemplateOf(site.Attribute),
        Named(site.Attribute, CodeName) ?? Code, Reads(property.Type).Presence);

    private (ValidationPresence Presence, ITypeSymbol Type) Reads(ITypeSymbol type)
    {
        if (PreferInner && Inner(type) is { } wrapped) return wrapped;
        return TakesBare(type) ? (ValidationPresence.Plain, type) : Inner(type)!.Value;
    }

    internal ITypeSymbol ValueTypeOf(ITypeSymbol type) => Takes(type) ? Reads(type).Type : type;

    internal string? Problem(ValidationSite site) =>
        BoundProblem?.Invoke(site.Type, site.Attribute) ?? Resolve?.Invoke(site).Problem;

    internal Func<ValidationSite, MethodResolution>? Resolve { get; init; }

    internal bool PreferInner { get; init; }

    // The default text of the rule for this attribute: the exclusive one when the attribute is written with Exclusive = true
    // and the kind has one.
    private string TemplateOf(AttributeData attribute) =>
        ExclusiveTemplate is { } exclusive && NamedFlag(attribute, NumericBounds.ExclusiveName) ? exclusive : Template;

    // A named bool argument of the attribute (Exclusive): true only when it was written true.
    internal static bool NamedFlag(AttributeData attribute, string name) => attribute.NamedArguments
        .Any(argument => argument.Key == name && Equals(argument.Value.Value, true));

    internal static string? Named(AttributeData attribute, string name) => attribute.NamedArguments
        .Where(argument => argument.Key == name && argument.Value.Kind == TypedConstantKind.Primitive)
        .Select(argument => argument.Value.Value as string).FirstOrDefault();
}
