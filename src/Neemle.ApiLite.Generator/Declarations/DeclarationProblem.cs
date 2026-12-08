using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record DeclarationProblem(string Id, EquatableArray<string> Arguments, DeclarationLocation Where)
{
    internal static DeclarationProblem Of(
        DiagnosticDescriptor descriptor, DeclarationLocation where, params string[] arguments) =>
        new(descriptor.Id, arguments.ToImmutableArray(), where);
}
