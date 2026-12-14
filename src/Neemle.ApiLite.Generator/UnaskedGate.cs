using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class UnaskedGate
{
    internal const string NobodyAuthenticated = "the tool authenticates nobody; add [Authorize], or remove the gate";

    private const string Controller = "Neemle.ApiLite.ApiControllerAttribute";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string Overridden = "an overridden or implemented method";
    private const string Parameter = "a parameter";
    private const string Assembly = "the assembly";

    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE063", "A declared gate attribute is never asked", "{0}: the gate attribute [{1}] is never asked: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private sealed record Finding(string Carrier, string Gate, string Why, DeclarationLocation? Site);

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
                NeverAsked, finding.Site?.ToLocation(), finding.Carrier, finding.Gate, finding.Why));
    }

    private static EquatableArray<Finding> Find(
        Compilation compilation, ModelDeclarations declarations, CancellationToken cancellation) =>
        declarations.Gates.Length == 0
            ? EquatableArray<Finding>.Empty
            : new Search(compilation, declarations.Gates).Run(cancellation);

    private static string Elsewhere(string place) =>
        "it is on " + place + ", and a gate is read from the action or tool method only; put it on that method";

    private static string Derived(GateDeclaration gate)
    {
        var declared = GateDiagnostics.Display(gate.Attribute);
        return "it derives from the gate attribute [" + declared + "], and a gate is matched by its exact class; "
            + "declare it with [assembly: ApiLiteGate] or apply [" + declared + "]";
    }

    private sealed class Search(Compilation compilation, EquatableArray<GateDeclaration> gates)
    {
        private readonly Dictionary<string, GateDeclaration> _declared =
            gates.ToDictionary(g => g.Attribute, System.StringComparer.Ordinal);

        private readonly ImmutableArray<Finding>.Builder _found = ImmutableArray.CreateBuilder<Finding>();
        private readonly HashSet<(string, string, string)> _reported = [];

        internal EquatableArray<Finding> Run(CancellationToken cancellation)
        {
            foreach (var type in Carriers())
            {
                cancellation.ThrowIfCancellationRequested();
                if (type.GetAttributes().FirstOrDefault(a => Match(a) is not null) is { } gate)
                    Check(type, gate, OnAType);
            }

            foreach (var action in Actions())
            {
                cancellation.ThrowIfCancellationRequested();
                Action(action);
            }

            foreach (var attribute in compilation.Assembly.GetAttributes())
                Check(compilation.Assembly, attribute, Elsewhere(Assembly));

            return _found.ToImmutable();
        }

        private (GateDeclaration Gate, bool Exact)? Match(AttributeData attribute)
        {
            for (var at = attribute.AttributeClass; at is not null; at = at.BaseType)
                if (_declared.TryGetValue(SymbolNames.MetadataName(at), out var gate))
                    return (gate, SymbolEqualityComparer.Default.Equals(at, attribute.AttributeClass));
            return null;
        }

        private void Check(ISymbol carrier, AttributeData attribute, string? whenExact)
        {
            if (Match(attribute) is not { } match) return;
            if ((match.Exact ? whenExact : Derived(match.Gate)) is not { } why) return;
            var name = Name(carrier);
            var gate = GateDiagnostics.Display(attribute.MetadataClassName()!);
            if (_reported.Add((name, gate, why))) _found.Add(new Finding(name, gate, why, SiteOf(attribute)));
        }

        private void Action(IMethodSymbol action)
        {
            foreach (var attribute in action.GetAttributes()) Check(action, attribute, null);
            Signature(action, action);
            foreach (var behind in Behind(action))
            {
                foreach (var attribute in behind.GetAttributes())
                    Check(action, attribute, Carries(action, attribute) ? null : Elsewhere(Overridden));
                Signature(action, behind);
            }
        }

        private void Signature(IMethodSymbol action, IMethodSymbol method)
        {
            var written = method.Parameters.SelectMany(p => p.GetAttributes()).Concat(method.GetReturnTypeAttributes());
            foreach (var attribute in written) Check(action, attribute, Elsewhere(Parameter));
        }

        private bool Carries(IMethodSymbol action, AttributeData written) =>
            Match(written) is { Exact: true } match && action.GetAttributes().Any(own =>
                own.MetadataClassName() == match.Gate.Attribute
                && ActionSecurity.Argument(match.Gate, own) == ActionSecurity.Argument(match.Gate, written));

        private static IEnumerable<IMethodSymbol> Behind(IMethodSymbol action)
        {
            var chain = new List<IMethodSymbol>();
            for (var at = action; at is not null; at = at.OverriddenMethod) chain.Add(at);
            var type = action.ContainingType;
            var contracts = type.AllInterfaces
                .SelectMany(contract => contract.GetMembers().OfType<IMethodSymbol>())
                .Where(member => chain.Contains(
                    type.FindImplementationForInterfaceMember(member), SymbolEqualityComparer.Default));
            return chain.Skip(1).Concat(contracts);
        }

        private IEnumerable<IMethodSymbol> Actions() =>
            RemovedAuthorizerMember.Types(compilation.Assembly.GlobalNamespace)
                .Where(type => ApiGenerator.HasAttr(type, Controller))
                .SelectMany(type => ApiGenerator.VerbActions(type).Select(x => x.Method))
                .Concat(McpToolGenerator.Actions(compilation))
                .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default);

        private IEnumerable<INamedTypeSymbol> Carriers()
        {
            var own = RemovedAuthorizerMember.Types(compilation.Assembly.GlobalNamespace);
            var served = McpToolGenerator.Scanned(compilation)
                .Where(a => !SymbolEqualityComparer.Default.Equals(a, compilation.Assembly))
                .SelectMany(a => RemovedAuthorizerMember.Types(a.GlobalNamespace))
                .Where(HoldsTool);
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var type in own.Concat(served).Where(HoldsMethods))
                for (var at = type; at is not null && seen.Add(at.OriginalDefinition); at = at.BaseType)
                    yield return at.OriginalDefinition;
        }

        private static bool HoldsTool(INamedTypeSymbol type)
        {
            for (var at = type; at is not null; at = at.BaseType)
                if (at.GetMembers().OfType<IMethodSymbol>().Any(m =>
                        m.GetAttributes().Any(x => x.ClassName() == McpToolGenerator.ToolAttribute)))
                    return true;
            return false;
        }

        private static bool HoldsMethods(INamedTypeSymbol type) =>
            type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface;

        private string Name(ISymbol carrier)
        {
            var name = carrier switch
            {
                IAssemblySymbol assembly => assembly.Name,
                IMethodSymbol method => method.ContainingType.ToDisplayString() + "." + method.Name,
                _ => carrier.ToDisplayString(),
            };
            var home = carrier.ContainingAssembly;
            return home is null || SymbolEqualityComparer.Default.Equals(home, compilation.Assembly)
                ? name
                : name + " (assembly " + home.Name + ")";
        }

        private DeclarationLocation? SiteOf(AttributeData attribute) =>
            attribute.ApplicationSyntaxReference is { } written && compilation.ContainsSyntaxTree(written.SyntaxTree)
                ? DeclarationLocation.Of(attribute)
                : null;
    }
}
