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
    Func<ITypeSymbol, AttributeData, EquatableArray<string>> ArgsOf)
{
    internal const string ErrorMessageName = "ErrorMessage";
    internal const string CodeName = "Code";

    internal TemplatePlaceholder Allowed { get; init; } = TemplatePlaceholder.Name | TemplatePlaceholder.Field;

    // What a strict kind takes, in words, for the diagnostic that refuses it a member of another type (APILITE042). A
    // kind that is not strict never refuses a type, so it needs none.
    internal string AcceptedTypes { get; init; } = "";

    // Whether the attribute is read on a member of this type. A kind that is not strict asks Accepts about the member's
    // own type only. A strict kind also takes a member of Nullable<T> when it takes T: an absent value is no value to
    // check, so a bound on a number reads the same on `int` and on `int?`.
    internal bool Takes(ITypeSymbol type) =>
        Accepts(type) || (Strict && type is INamedTypeSymbol
        {
            IsGenericType: true, ConstructedFrom.SpecialType: SpecialType.System_Nullable_T,
        } nullable && Accepts(nullable.TypeArguments[0]));

    internal ValidationRule Rule(IPropertySymbol property, AttributeData attribute) => new(
        Kind, property.Name, Casing.Camel(property.Name), ArgsOf(property.Type, attribute),
        Named(attribute, ErrorMessageName) ?? Template, Named(attribute, CodeName) ?? Code);

    internal static string? Named(AttributeData attribute, string name) => attribute.NamedArguments
        .Where(argument => argument.Key == name && argument.Value.Kind == TypedConstantKind.Primitive)
        .Select(argument => argument.Value.Value as string).FirstOrDefault();
}
