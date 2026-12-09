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

    internal ValidationRule Rule(IPropertySymbol property, AttributeData attribute) => new(
        Kind, property.Name, Casing.Camel(property.Name), ArgsOf(property.Type, attribute),
        Named(attribute, ErrorMessageName) ?? Template, Named(attribute, CodeName) ?? Code);

    internal static string? Named(AttributeData attribute, string name) => attribute.NamedArguments
        .Where(argument => argument.Key == name && argument.Value.Kind == TypedConstantKind.Primitive)
        .Select(argument => argument.Value.Value as string).FirstOrDefault();
}
