using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class AccessScope
{
    internal AccessScope(Compilation compilation, ModelDeclarations declarations)
    {
        Compilation = compilation;
        Declarations = declarations;
        Referenced = [.. McpToolGenerator.Scanned(compilation).Where(a => !IsOwn(a))];
        Family = new GateFamily(compilation, Referenced);
        Hosts = RemovedAuthorizerMember.Types(compilation.Assembly.GlobalNamespace)
            .Any(t => ApiGenerator.HasAttr(t, McpToolGenerator.HostAttribute));
        Calls =
        [
            .. Actions(compilation.Assembly, Family.Own), .. Tools(),
            .. Referenced.Where(Generated).SelectMany(Actions),
        ];
    }

    internal Compilation Compilation { get; }

    internal ModelDeclarations Declarations { get; }

    internal IReadOnlyList<IAssemblySymbol> Referenced { get; }

    internal GateFamily Family { get; }

    internal bool Hosts { get; }

    internal IReadOnlyList<ServedCall> Calls { get; }

    internal bool IsOwn(ISymbol symbol) => SymbolEqualityComparer.Default.Equals(
        symbol as IAssemblySymbol ?? symbol.ContainingAssembly, Compilation.Assembly);

    internal string Name(ISymbol carrier)
    {
        var name = Bare(carrier);
        return carrier is IAssemblySymbol or IModuleSymbol || IsOwn(carrier)
            ? name
            : name + " (assembly " + carrier.ContainingAssembly.Name + ")";
    }

    private static string Bare(ISymbol symbol)
    {
        var tail = "";
        while (true)
        {
            switch (symbol)
            {
                case IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda:
                    tail = " (lambda)" + tail;
                    symbol = lambda.ContainingSymbol;
                    continue;
                case IMethodSymbol { MethodKind: MethodKind.LocalFunction } local:
                    tail = "." + local.Name + tail;
                    symbol = local.ContainingSymbol;
                    continue;
                default:
                    return Named(symbol) + tail;
            }
        }
    }

    private static string Named(ISymbol symbol) => symbol switch
    {
        IAssemblySymbol assembly => assembly.Name,
        IModuleSymbol module => module.ContainingAssembly.Name,
        IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } method =>
            method.ContainingType.ToDisplayString() + "." + method.Name,
        _ => symbol.ToDisplayString(),
    };

    private static bool Generated(IAssemblySymbol assembly) => assembly.GetTypeByMetadataName(
        CsEmit.GeneratedNamespace + "." + ApiGenerator.AsmToken(assembly.Name) + "Endpoints") is not null;

    private IEnumerable<ServedCall> Actions(IAssemblySymbol assembly) =>
        Actions(assembly, Family.DeclaredBy(assembly));

    private static IEnumerable<ServedCall> Actions(
        IAssemblySymbol assembly, System.Collections.Immutable.ImmutableHashSet<INamedTypeSymbol> declared) =>
        RemovedAuthorizerMember.Types(assembly.GlobalNamespace)
            .Where(ApiPipeline.IsEmitted)
            .SelectMany(ApiGenerator.VerbActions)
            .Select(x => new ServedCall(x.Method, true, declared, x.Route, x.Tokens));

    private IEnumerable<ServedCall> Tools()
    {
        var declared = Hosts ? Family.Own : Family.All;
        return McpToolGenerator.Actions(Compilation)
            .Where(m => Hosts || IsOwn(m))
            .Select(m => new ServedCall(m, false, declared));
    }
}
