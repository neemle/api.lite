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

    private sealed record Finding(string Carrier, string Gate, DeclarationLocation? Site);

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ModelDeclarations> declarations) =>
        context.RegisterApiLiteOutput(
            context.CompilationProvider.Combine(declarations).ReadUnlessStoodDown(
                standDown, static (pair, cancellation) => Find(pair.Left, pair.Right, cancellation),
                EquatableArray<Finding>.Empty),
            Report);

    private static void Report(SourceProductionContext spc, EquatableArray<Finding> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(
                Dropped, finding.Site?.ToLocation(), finding.Carrier, finding.Gate));
    }

    private static EquatableArray<Finding> Find(
        Compilation compilation, ModelDeclarations declarations, CancellationToken cancellation)
    {
        if (declarations.Gates.Length == 0) return EquatableArray<Finding>.Empty;
        var found = new List<Finding>();
        var generated = UnaskedGate.Calls(compilation, declarations)
            .Where(c => !c.Rest || UnaskedGate.IsOwn(compilation, c.Method));
        foreach (var call in generated)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var attribute in ActionSecurity.Honoured(call.Method))
            {
                var gate = declarations.Gates.FirstOrDefault(g => g.Attribute == attribute.MetadataClassName());
                if (gate is null || Passed(gate, attribute)) continue;
                var site = UnaskedGate.IsOwn(compilation, call.Method) ? DeclarationLocation.Of(attribute) : null;
                found.Add(new Finding(
                    UnaskedGate.Name(compilation, call.Method), GateDiagnostics.Display(gate.Attribute), site));
            }
        }

        return found.Distinct().ToImmutableArray();
    }

    private static bool Passed(GateDeclaration gate, AttributeData attribute) =>
        attribute.NamedArguments.Length == 0
        && (attribute.ConstructorArguments.Length == 0
            || (gate.TakesArgument && attribute.ConstructorArguments.Length == 1
                && attribute.ConstructorArguments[0].Type!.SpecialType == SpecialType.System_String));
}
