using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record GateCandidate(
    string Name, INamedTypeSymbol Host, AttributeData Attribute, DeclarationLocation Where);
