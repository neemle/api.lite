using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class HostShapes
{
    internal static HostShape Reach(Compilation compilation, ITypeSymbol id) =>
        Shape(compilation, Special(compilation, SpecialType.System_Boolean),
            ("caller", Guid(compilation)), ("id", id));

    internal static HostShape Gate(Compilation compilation, ITypeSymbol id, bool takesArgument) =>
        takesArgument
            ? Shape(compilation, Special(compilation, SpecialType.System_Boolean),
                ("caller", Guid(compilation)), ("id", id),
                ("argument", Special(compilation, SpecialType.System_String)))
            : Reach(compilation, id);

    internal static HostShape ParentOf(Compilation compilation, ITypeSymbol id, ITypeSymbol parentId) =>
        Shape(compilation, DeclaredTypes.NullableOf(compilation, parentId), ("id", id));

    internal static HostShape Permission(Compilation compilation, ITypeSymbol id) =>
        Shape(compilation, Special(compilation, SpecialType.System_Boolean),
            ("caller", Guid(compilation)), ("id", id), ("permission", Special(compilation, SpecialType.System_String)));

    internal static HostShape Resolve(Compilation compilation, ITypeSymbol id) =>
        Shape(compilation, DeclaredTypes.NullableOf(compilation, id),
            ("kind", Special(compilation, SpecialType.System_String)),
            ("idValue", Special(compilation, SpecialType.System_String)));

    internal static INamedTypeSymbol Guid(Compilation compilation) => DeclaredTypes.Named(compilation, "System.Guid");

    internal static ITypeSymbol Special(Compilation compilation, SpecialType type) => compilation.GetSpecialType(type);

    internal static INamedTypeSymbol Task(Compilation compilation) =>
        DeclaredTypes.Named(compilation, "System.Threading.Tasks.Task");

    private static HostShape Shape(
        Compilation compilation, ITypeSymbol result, params (string Name, ITypeSymbol Type)[] parameters) =>
        new(DeclaredTypes.Named(compilation, "System.Threading.Tasks.Task`1").Construct(result),
            parameters.ToImmutableArray());
}
