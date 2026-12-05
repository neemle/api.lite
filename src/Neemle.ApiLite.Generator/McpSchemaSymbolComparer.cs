using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// How the schema walk tells two records apart (APIL-63): the same type by the compiler's own comparison, and the same
// nullable annotations on the type arguments it is spelt with. SymbolEqualityComparer.Default ignores the annotation
// (Box<Addr?> and Box<Addr> would be one record, and one of them would publish the other's nullability) and
// SymbolEqualityComparer.IncludeNullability tells code where annotations are off (oblivious) from code where they are
// on and absent, so one record would get two identical definitions. Here an oblivious argument and an unannotated one
// are the same, an annotated one is another.
internal sealed class McpSchemaSymbolComparer : IEqualityComparer<INamedTypeSymbol>
{
    internal static readonly McpSchemaSymbolComparer Instance = new();

    // The display format that writes the '?' of an annotated reference type, which an oblivious type does not get.
    private static readonly SymbolDisplayFormat Spelling = SymbolDisplayFormat.CSharpErrorMessageFormat;

    public bool Equals(INamedTypeSymbol? x, INamedTypeSymbol? y) =>
        SymbolEqualityComparer.Default.Equals(x, y)
        && (x is null || x.ToDisplayString(Spelling) == y!.ToDisplayString(Spelling));

    public int GetHashCode(INamedTypeSymbol obj) => SymbolEqualityComparer.Default.GetHashCode(obj);
}
