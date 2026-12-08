using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ModelCandidate(
    ModelDeclaration Model, ITypeSymbol Id, INamedTypeSymbol Service, DeclarationLocation Where);
