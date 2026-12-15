using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ItemCounts
{
    internal const string AcceptedTypes = "T[], List<T>, IReadOnlyList<T> and IReadOnlyCollection<T>";

    private const string ByLength = "Length";

    private const string ByCount = "Count";

    private static readonly string[] Counted =
    [
        "System.Collections.Generic.List<T>",
        "System.Collections.Generic.IReadOnlyList<T>",
        "System.Collections.Generic.IReadOnlyCollection<T>",
    ];

    internal static bool Accepts(ITypeSymbol type) => SizeMember(type) is not null;

    internal static EquatableArray<string> Args(ITypeSymbol type, AttributeData attribute) =>
        [Text(Bound(attribute)), SizeMember(type)!];

    internal static string? Problem(AttributeData attribute) => Bound(attribute) is < 0 and var bound
        ? $"a bound of 0 or more ({Text(bound)} is not)"
        : null;

    internal static string? Contradiction(AttributeData minimum, AttributeData maximum) =>
        Bound(minimum) > Bound(maximum)
            ? $"bounds that leave a size to accept (the minimum {Text(Bound(minimum))} and the maximum "
              + $"{Text(Bound(maximum))} leave none)"
            : null;

    private static string? SizeMember(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { IsSZArray: true } => ByLength,
        INamedTypeSymbol named when Counted.Contains(named.OriginalDefinition.ToDisplayString()) => ByCount,
        _ => null,
    };

    private static int Bound(AttributeData attribute) =>
        attribute.ConstructorArguments is [{ Kind: TypedConstantKind.Primitive, Value: int bound }, ..] ? bound : 0;

    private static string Text(int bound) => bound.ToString(CultureInfo.InvariantCulture);
}
