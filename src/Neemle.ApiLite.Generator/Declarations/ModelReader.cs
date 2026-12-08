using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ModelReader
{
    internal static List<ModelCandidate> Read(Compilation compilation)
    {
        var candidates = new List<ModelCandidate>();
        foreach (var attribute in DeclarationAttributes.Of(compilation, DeclarationAttributes.Model))
            if (attribute.TypeArg(1) is { } id && attribute.TypeArg(2) is INamedTypeSymbol service)
                candidates.Add(new ModelCandidate(
                    Declared(attribute, id, service), id, service, DeclarationLocation.Of(attribute)));
        return candidates;
    }

    private static ModelDeclaration Declared(AttributeData attribute, ITypeSymbol id, INamedTypeSymbol service) =>
        new(attribute.Text(0) ?? "", DeclaredTypes.Qualified(id), DeclaredTypes.Qualified(service),
            attribute.Named("Parent"),
            new ModelMethods(
                attribute.Named("Reach"), attribute.Named("ParentOf"), attribute.Named("Permission"),
                attribute.Named("Resolve")));
}
