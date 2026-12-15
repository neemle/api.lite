using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal readonly struct ToolSite(string where, bool referenced)
{
    internal static ToolSite Of(IMethodSymbol action, Compilation compilation, string tool)
    {
        var referenced = !SymbolEqualityComparer.Default.Equals(action.ContainingAssembly, compilation.Assembly);
        var named = $"{action.ContainingType.ToDisplayString()}.{action.Name} ([McpTool(\"{tool}\")])";
        var where = referenced ? named + " (assembly " + action.ContainingAssembly.Name + ")" : named;
        return new ToolSite(where, referenced);
    }

    internal Diagnostic Create(DiagnosticDescriptor descriptor, Location? site, params object?[] more) =>
        ReferenceRemedy.Create(descriptor, site, referenced, [where, .. more]);

    internal void Report(
        SourceProductionContext spc, DiagnosticDescriptor descriptor, Location? site, params object?[] more) =>
        spc.ReportDiagnostic(Create(descriptor, site, more));
}
