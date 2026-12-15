using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private static IEnumerable<IMethodSymbol> RecordActions(INamedTypeSymbol type) =>
            type.IsRecord && ApiGenerator.HasAttr(type, ApiPipeline.ControllerAttribute)
                ? ApiGenerator.VerbActions(type).Select(a => a.Method)
                : [];

        private bool RecordAction(IMethodSymbol method) =>
            _served.Of(method).Count == 0
            && RecordActions(method.ContainingType).Any(a => SymbolEqualityComparer.Default.Equals(a, method));

        private static string RecordMethod(INamedTypeSymbol type)
        {
            var name = type.ToDisplayString();
            return "it is not on an action or tool the generator serves, because " + name + " is a record and the "
                + "routes of a record are not mapped; declare " + name + " as a class with [Authorize], which maps "
                + "every action it declares, or remove this one";
        }

        private static string RecordSignature(INamedTypeSymbol type)
        {
            var name = type.ToDisplayString();
            return "it is on a parameter or return value in " + name + ", a record, whose routes are not mapped; "
                + "declare " + name + " as a class with [Authorize] and put it on that method, or remove this one";
        }

        private static string RecordClass(INamedTypeSymbol type)
        {
            var name = type.ToDisplayString();
            return "it is on " + name + ", a record, whose routes are not mapped, so ApiLite protects no call of it; "
                + "declare " + name + " as a class, which maps every action it declares under this [Authorize], or "
                + "remove this one";
        }

        private string OnType(INamedTypeSymbol type) =>
            RecordActions(type).Any(a => _served.Of(a).Count == 0)
                ? "it is on a type, and a gate is read from a method only; " + type.ToDisplayString() + " is a record, "
                    + "whose routes are not mapped, so declare it as a class with [Authorize] and put the gate on "
                    + "each action or tool, or remove it"
                : OnAType;
    }
}
