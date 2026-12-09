using System;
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
    internal ValidationRule Rule(IPropertySymbol property, AttributeData attribute) => new(
        Kind, property.Name, Casing.Camel(property.Name), ArgsOf(property.Type, attribute), Template, Code);
}
