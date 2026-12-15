using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class RemovedAuthorizerMember
{
    private const string Authorizer = "Neemle.ApiLite.IAuthorizer";
    private const string Method = "HasPermissionAsync";

    internal static readonly DiagnosticDescriptor NeverCalled = new(
        "APILITE062", "ApiLite does not call a removed IAuthorizer member",
        "'{0}'{1} implements IAuthorizer and also has a public HasPermissionAsync(string, string, Guid?). ApiLite asks "
            + "only HasPermissionAsync(userId, permission) and never calls this method itself. {2}.",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal sealed record Finding(string Type, string Assembly, DeclarationLocation? Site, string Remedy);

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown) =>
        context.RegisterApiLiteOutput(
            context.CompilationProvider.ReadUnlessStoodDown(standDown, Find, EquatableArray<Finding>.Empty), Report);

    private static void Report(SourceProductionContext spc, EquatableArray<Finding> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(
                NeverCalled, finding.Site?.ToLocation(), finding.Type, finding.Assembly, finding.Remedy));
    }

    private static EquatableArray<Finding> Find(Compilation compilation, CancellationToken cancellation)
    {
        if (compilation.GetTypeByMetadataName(Authorizer) is not { } authorizer) return EquatableArray<Finding>.Empty;
        var found = ImmutableArray.CreateBuilder<Finding>();
        foreach (var type in Scanned(compilation, authorizer.ContainingAssembly.Name)
                     .SelectMany(assembly => Types(assembly.GlobalNamespace)))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Unasked(type, authorizer) is { } method)
                found.Add(new Finding(
                    type.ToDisplayString(), Named(compilation, type.ContainingAssembly),
                    SiteOf(method) ?? SiteOf(type), Remedy(compilation, type, method)));
        }

        return found.ToImmutable();
    }

    private const string Move = "move its check into the two-argument method or into a Permission method of "
        + "[assembly: ApiLiteModel], then remove or rename it";

    private const string Drop = "remove or rename the method, moving its check into the two-argument method or into a "
        + "Permission method of [assembly: ApiLiteModel] if it has one";

    private static string Remedy(Compilation compilation, INamedTypeSymbol type, IMethodSymbol method)
    {
        var declaring = method.ContainingAssembly;
        if (SymbolEqualityComparer.Default.Equals(declaring, compilation.Assembly)) return Capital(Move);
        if (SymbolEqualityComparer.Default.Equals(declaring, type.ContainingAssembly))
            return Capital(Move) + "; " + ReferenceRemedy.Text;
        var inherited = "Its check lives in '" + method.ContainingType.ToDisplayString() + "' (assembly "
            + declaring.Name + "): fix assembly " + declaring.Name + " (" + Drop + "), or ";
        return SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly)
            ? inherited + "implement IAuthorizer on a class that does not inherit it"
            : inherited + "remove the reference to " + type.ContainingAssembly.Name;
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static string Named(Compilation compilation, IAssemblySymbol assembly) =>
        SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly) ? "" : $" (assembly {assembly.Name})";

    private static IEnumerable<IAssemblySymbol> Scanned(Compilation compilation, string carrier) =>
        new[] { compilation.Assembly }.Concat(compilation.SourceModule.ReferencedAssemblySymbols
            .Where(a => a.Name != carrier
                && a.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == carrier))));

    internal static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
    {
        var namespaces = new Stack<INamespaceSymbol>([ns]);
        while (namespaces.Count > 0)
        {
            var at = namespaces.Pop();
            var types = new Stack<INamedTypeSymbol>(at.GetTypeMembers().Reverse());
            while (types.Count > 0)
            {
                var type = types.Pop();
                yield return type;
                foreach (var nested in type.GetTypeMembers().Reverse()) types.Push(nested);
            }

            foreach (var child in at.GetNamespaceMembers().Reverse()) namespaces.Push(child);
        }
    }

    private static IMethodSymbol? Unasked(INamedTypeSymbol type, INamedTypeSymbol authorizer)
    {
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return null;
        if (!type.AllInterfaces.Contains(authorizer, SymbolEqualityComparer.Default)) return null;
        for (var declaring = type; declaring is not null; declaring = declaring.BaseType)
            if (declaring.GetMembers(Method).OfType<IMethodSymbol>().FirstOrDefault(IsRemoved) is { } method)
                return method;
        return null;
    }

    private static bool IsRemoved(IMethodSymbol method) =>
        method is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, IsGenericMethod: false }
        && TakesTheRemovedParameters(method.Parameters) && IsTaskOfBool(method.ReturnType);

    private static bool TakesTheRemovedParameters(ImmutableArray<IParameterSymbol> parameters) =>
        parameters.Length == 3 && parameters.All(p => p.RefKind == RefKind.None)
        && parameters[0].Type.SpecialType == SpecialType.System_String
        && parameters[1].Type.SpecialType == SpecialType.System_String
        && IsNullableGuid(parameters[2].Type);

    private static bool IsNullableGuid(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
        && nullable.TypeArguments[0].ToDisplayString() == "System.Guid";

    private static bool IsTaskOfBool(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } task
        && task.OriginalDefinition.ToDisplayString() == "System.Threading.Tasks.Task<TResult>"
        && task.TypeArguments[0].SpecialType == SpecialType.System_Boolean;

    private static DeclarationLocation? SiteOf(ISymbol symbol) => symbol.Locations
        .Where(at => at.IsInSource)
        .Select(at => new DeclarationLocation(at.SourceTree!.FilePath, at.SourceSpan, at.GetLineSpan().Span))
        .FirstOrDefault();
}
