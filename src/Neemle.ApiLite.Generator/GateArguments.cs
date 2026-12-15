using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class GateArguments
{
    internal static readonly DiagnosticDescriptor Dropped = new(
        "APILITE065", "A gate argument never reaches the gate method",
        "{0}: an argument of [{1}] never reaches the gate method: a gate passes one string constructor argument and "
            + "nothing else",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal sealed record Finding(string Carrier, string Gate, DeclarationLocation? Site);

    internal static void Report(SourceProductionContext spc, EquatableArray<Finding> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(
                Dropped, finding.Site?.ToLocation(), finding.Carrier, finding.Gate));
    }

    internal static EquatableArray<Finding> Find(AccessScope scope, CancellationToken cancellation)
    {
        var gates = scope.Declarations.Gates;
        if (gates.Length == 0) return EquatableArray<Finding>.Empty;
        var found = new List<Finding>();
        foreach (var call in scope.Calls.Where(c => !c.Rest || scope.IsOwn(c.Method)))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var attribute in ActionSecurity.Honoured(call.Method))
            {
                var gate = gates.FirstOrDefault(g => g.Attribute == attribute.MetadataClassName());
                if (gate is null || Passed(gate, attribute)) continue;
                var site = scope.IsOwn(call.Method) ? DeclarationLocation.Of(attribute) : null;
                found.Add(new Finding(scope.Name(call.Method), GateDiagnostics.Display(gate.Attribute), site));
            }
        }

        return found.Distinct().ToImmutableArray();
    }

    private static bool Passed(GateDeclaration gate, AttributeData attribute)
    {
        if (attribute.NamedArguments.Length > 0) return false;
        var carrying = Enumerable.Range(0, attribute.ConstructorArguments.Length)
            .Where(i => Carries(attribute, i))
            .ToList();
        return carrying.Count == 0
            || (carrying.Count == 1 && carrying[0] == 0 && gate.TakesArgument
                && attribute.ConstructorArguments[0].Type!.SpecialType == SpecialType.System_String);
    }

    private static bool Carries(AttributeData attribute, int index)
    {
        if (attribute.AttributeConstructor is not { } constructor) return true;
        var parameter = constructor.Parameters[index];
        var argument = attribute.ConstructorArguments[index];
        if (parameter.GetAttributes().Any(IsCallerInformation)) return false;
        if (parameter.IsParams) return argument.IsNull || argument.Values.Length > 0;
        return !parameter.HasExplicitDefaultValue || !IsDefault(argument, parameter.ExplicitDefaultValue);
    }

    private static bool IsCallerInformation(AttributeData attribute) =>
        attribute.AttributeClass is { Name: var name, ContainingNamespace: { } ns }
        && name.StartsWith("Caller", System.StringComparison.Ordinal)
        && ns.ToDisplayString() == "System.Runtime.CompilerServices";

    private static bool IsDefault(TypedConstant argument, object? value) =>
        argument.Kind == TypedConstantKind.Array
            ? argument.IsNull && value is null
            : Equals(argument.Value, value);
}
