using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class UnaskedGate
{
    internal const string NobodyAuthenticated = "the tool authenticates nobody; add [Authorize], or remove the gate";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE063", "A declared gate attribute is never asked", "{0}: the gate attribute [{1}] is never asked: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private sealed record Finding(string Type, string Gate, DeclarationLocation? Site);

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
                NeverAsked, finding.Site?.ToLocation(), finding.Type, finding.Gate, OnAType));
    }

    private static EquatableArray<Finding> Find(
        Compilation compilation, ModelDeclarations declarations, CancellationToken cancellation)
    {
        if (declarations.Gates.Length == 0) return EquatableArray<Finding>.Empty;
        var gates = new HashSet<string?>(declarations.Gates.Select(g => g.Attribute));
        var found = ImmutableArray.CreateBuilder<Finding>();
        foreach (var type in Carriers(compilation))
        {
            cancellation.ThrowIfCancellationRequested();
            if (type.GetAttributes().FirstOrDefault(a => gates.Contains(a.MetadataClassName())) is { } gate)
                found.Add(new Finding(
                    type.ToDisplayString(), GateDiagnostics.Display(gate.MetadataClassName()!), SiteOf(gate)));
        }

        return found.ToImmutable();
    }

    private static IEnumerable<INamedTypeSymbol> Carriers(Compilation compilation)
    {
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var type in RemovedAuthorizerMember.Types(compilation.Assembly.GlobalNamespace).Where(HoldsMethods))
            for (var at = type; at is not null && seen.Add(at.OriginalDefinition); at = at.BaseType)
                yield return at.OriginalDefinition;
    }

    private static bool HoldsMethods(INamedTypeSymbol type) =>
        type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface;

    private static DeclarationLocation? SiteOf(AttributeData attribute) =>
        attribute.ApplicationSyntaxReference is null ? null : DeclarationLocation.Of(attribute);
}
