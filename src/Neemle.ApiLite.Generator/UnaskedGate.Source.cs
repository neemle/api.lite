using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private void Sweep(CancellationToken cancellation)
        {
            foreach (var tree in _compilation.SyntaxTrees)
            {
                cancellation.ThrowIfCancellationRequested();
                var written = tree.GetRoot(cancellation).DescendantNodes().OfType<AttributeSyntax>().ToList();
                if (written.Count == 0) continue;
                var model = _compilation.GetSemanticModel(tree);
                foreach (var node in written)
                    if (model.GetTypeInfo(node, cancellation).Type is INamedTypeSymbol type
                        && Written(model, node, type) is { } use)
                        Judge(use, null);
            }
        }

        private Use? Written(SemanticModel model, AttributeSyntax node, INamedTypeSymbol type)
        {
            var (target, place) = Target(model, (AttributeListSyntax)node.Parent!);
            if (target is null) return null;
            var site = new DeclarationLocation(
                node.SyntaxTree.FilePath, node.Span, node.SyntaxTree.GetLineSpan(node.Span).Span);
            if (place is not (Place.Method or Place.Signature)) return new Use(type, target, place, null, site);
            var data = Data(node, target, place);
            return new Use(type, target, data is null ? Place.Other : place, data, site);
        }

        private static AttributeData? Data(AttributeSyntax node, ISymbol target, Place place)
        {
            var written = place == Place.Signature && target is IMethodSymbol method
                ? method.GetReturnTypeAttributes()
                : target.GetAttributes();
            return written.FirstOrDefault(a => a.ApplicationSyntaxReference!.GetSyntax() == node);
        }

        private (ISymbol? Target, Place Place) Target(SemanticModel model, AttributeListSyntax list)
        {
            var named = list.Target?.Identifier.ValueText;
            if (named == "assembly") return (_compilation.Assembly, Place.Assembly);
            if (named == "module") return (_compilation.SourceModule, Place.Module);
            var declared = Declared(model, list.Parent!);
            var returned = named == "return";
            return declared switch
            {
                IMethodSymbol method => (Definition(method), returned ? Place.Signature : Place.Method),
                IParameterSymbol { ContainingSymbol: IMethodSymbol method } parameter =>
                    (Definition(method).Parameters[parameter.Ordinal], Place.Signature),
                IParameterSymbol parameter => (parameter, Place.Signature),
                INamedTypeSymbol { DelegateInvokeMethod: { } invoke } when returned => (invoke, Place.Signature),
                INamedTypeSymbol type => (type, Place.Type),
                _ => (declared, Place.Other),
            };
        }

        private static ISymbol? Declared(SemanticModel model, SyntaxNode owner) => owner switch
        {
            BaseFieldDeclarationSyntax field => model.GetDeclaredSymbol(field.Declaration.Variables[0]),
            LambdaExpressionSyntax lambda => model.GetSymbolInfo(lambda).Symbol,
            _ => model.GetDeclaredSymbol(owner),
        };

        private static IMethodSymbol Definition(IMethodSymbol method) => method.PartialDefinitionPart ?? method;
    }
}
