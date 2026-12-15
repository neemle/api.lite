using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private readonly Dictionary<(ISymbol, bool), ImmutableArray<AttributeData>> _written = [];

        private void Sweep(CancellationToken cancellation)
        {
            foreach (var tree in scope.Compilation.SyntaxTrees)
            {
                cancellation.ThrowIfCancellationRequested();
                var written = tree.GetRoot(cancellation).DescendantNodes().OfType<AttributeSyntax>().ToList();
                if (written.Count == 0) continue;
                var model = scope.Compilation.GetSemanticModel(tree);
                foreach (var node in written)
                    if (model.GetTypeInfo(node, cancellation).Type is INamedTypeSymbol type && KindOf(type) != Kind.None
                        && Written(model, node, type) is { } use)
                        Judge(use);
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

        private AttributeData? Data(AttributeSyntax node, ISymbol target, Place place)
        {
            var returned = place == Place.Signature && target is IMethodSymbol;
            if (!_written.TryGetValue((target, returned), out var attributes))
                _written[(target, returned)] = attributes = returned
                    ? ((IMethodSymbol)target).GetReturnTypeAttributes()
                    : target.GetAttributes();
            return attributes.FirstOrDefault(a => a.ApplicationSyntaxReference!.Span == node.Span
                && a.ApplicationSyntaxReference.SyntaxTree == node.SyntaxTree);
        }

        private (ISymbol? Target, Place Place) Target(SemanticModel model, AttributeListSyntax list)
        {
            var named = list.Target?.Identifier.ValueText;
            if (named == "assembly") return (scope.Compilation.Assembly, Place.Assembly);
            if (named == "module") return (scope.Compilation.SourceModule, Place.Module);
            var declared = Declared(model, list.Parent!);
            var returned = named == "return";
            return declared switch
            {
                IMethodSymbol { Parameters.Length: > 0 } method when named == "param" =>
                    (method.Parameters[method.Parameters.Length - 1], Place.Signature),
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
