using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Prints what Roslyn tells a generator, on the INPUT compilation, about values only a peer supplies.
[Generator]
public sealed class DumpGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Dump =
        new("DUMP", "dump", "{0}", "Probe", DiagnosticSeverity.Warning, true);

    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, (spc, c) =>
        {
            void Say(string text) => spc.ReportDiagnostic(Diagnostic.Create(Dump, Location.None, text));
            string Const(TypedConstant t) => t.Kind == TypedConstantKind.Array
                ? "Array[" + (t.IsNull ? "null" : string.Join(";", t.Values.Select(Const))) + "]"
                : t.Kind + "=" + (t.Kind == TypedConstantKind.Error ? "?" : t.Value?.ToString() ?? "null");
            void Attributes(ISymbol s)
            {
                foreach (var a in s.GetAttributes())
                {
                    var written = (a.ApplicationSyntaxReference?.GetSyntax() as AttributeSyntax)?.ArgumentList?.Arguments.Count ?? 0;
                    if (written == 0) continue;
                    Say($"ATTR {s.Name} {a.AttributeClass?.Name} written={written} ctor=({string.Join(",", a.ConstructorArguments.Select(Const))}) named=({string.Join(",", a.NamedArguments.Select(n => n.Key + ":" + Const(n.Value)))})");
                }
            }
            foreach (var tree in c.SyntaxTrees)
            {
                var model = c.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    if (node is ParameterSyntax p && model.GetDeclaredSymbol(p) is IParameterSymbol ps)
                    {
                        Attributes(ps);
                        if (p.Default != null)
                            Say($"DEFAULT {ps.Name} has={ps.HasExplicitDefaultValue} value={(ps.HasExplicitDefaultValue ? ps.ExplicitDefaultValue ?? "null" : "-")} constant={model.GetConstantValue(p.Default.Value).HasValue}");
                    }
                    else if (node is EnumMemberDeclarationSyntax e && model.GetDeclaredSymbol(e) is IFieldSymbol f)
                        Say($"ENUM {f.Name} constant={f.HasConstantValue}");
                    else if (node is PropertyDeclarationSyntax pd && model.GetDeclaredSymbol(pd) is IPropertySymbol prop)
                    {
                        Attributes(prop);
                        if (pd.ExpressionBody != null)
                            Say($"BODY {prop.Name} constant={model.GetConstantValue(pd.ExpressionBody.Expression).HasValue}");
                    }
                    else if (node is TypeDeclarationSyntax td && model.GetDeclaredSymbol(td) is INamedTypeSymbol type)
                        Attributes(type);
                }
            }
        });
}
