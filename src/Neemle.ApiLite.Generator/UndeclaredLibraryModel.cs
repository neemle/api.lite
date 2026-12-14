using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class UndeclaredLibraryModel
{
    private const string Controller = "Neemle.ApiLite.ApiControllerAttribute";

    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE064", "A referenced endpoint names a model that its assembly does not declare",
        "{0} (assembly {1}): route '{2}' names '{3}', a model this project declares, but assembly {1} generates the "
            + "endpoint without it, so its caller is never asked about that model; declare the model in {1} with "
            + "[assembly: ApiLiteModel]",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private sealed record Finding(string Action, string Assembly, string Route, string Token);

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
                NeverAsked, null, finding.Action, finding.Assembly, finding.Route, finding.Token));
    }

    private static EquatableArray<Finding> Find(
        Compilation compilation, ModelDeclarations declarations, CancellationToken cancellation)
    {
        if (declarations.Models.Length == 0) return EquatableArray<Finding>.Empty;
        var tokens = new HashSet<string>(declarations.Models.Select(m => m.Token), StringComparer.OrdinalIgnoreCase);
        cancellation.ThrowIfCancellationRequested();
        return McpToolGenerator.Scanned(compilation)
            .Where(a => !UnaskedGate.IsOwn(compilation, a))
            .SelectMany(a => Unasked(a, tokens))
            .ToImmutableArray();
    }

    private static IEnumerable<Finding> Unasked(IAssemblySymbol assembly, HashSet<string> host)
    {
        var declared = new HashSet<string?>(
            assembly.GetAttributes().Where(a => a.ClassName() == DeclarationAttributes.Model).Select(a => a.Text(0)),
            StringComparer.OrdinalIgnoreCase);
        var hooked = RemovedAuthorizerMember.Types(assembly.GlobalNamespace)
            .Where(t => ApiGenerator.HasAttr(t, Controller) && !ApiGenerator.HasSkipResourceGates(t));
        foreach (var action in hooked.SelectMany(ApiGenerator.VerbActions))
        foreach (var token in action.Tokens.Where(t => host.Contains(t) && !declared.Contains(t)).OrderBy(t => t))
            yield return new Finding(
                action.Method.ContainingType.ToDisplayString() + "." + action.Method.Name, assembly.Name,
                action.Route, token);
    }
}
