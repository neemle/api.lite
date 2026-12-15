using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ValidationSite(
    IPropertySymbol Declared, ITypeSymbol Type, AttributeData Attribute, IAssemblySymbol From);
