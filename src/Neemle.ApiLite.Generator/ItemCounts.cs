using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ItemCounts
{
    internal const string AcceptedTypes = "T[], List<T>, IReadOnlyList<T> and IReadOnlyCollection<T>";

    private const string ByLength = "Length";

    private const string ByCount = "Count";

    private const string CollectionOnly = "System.Collections.Generic.IReadOnlyCollection<T>";

    private static readonly string[] Counted =
    [
        "System.Collections.Generic.List<T>",
        "System.Collections.Generic.IReadOnlyList<T>",
        CollectionOnly,
    ];

    internal static bool Accepts(ITypeSymbol type) => SizeMember(type) is not null;

    internal static ITypeSymbol? ElementOf(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { IsSZArray: true } array => array.ElementType,
        INamedTypeSymbol named when Counted.Contains(named.OriginalDefinition.ToDisplayString()) =>
            named.TypeArguments[0],
        _ => null,
    };

    internal static bool IsIndexed(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() != CollectionOnly;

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

    private static int Bound(AttributeData attribute) => ValidationKind.IntArgument(attribute);

    private static string Text(int bound) => bound.ToString(CultureInfo.InvariantCulture);
}
