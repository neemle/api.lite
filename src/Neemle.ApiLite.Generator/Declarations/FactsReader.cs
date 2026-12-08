using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class FactsReader
{
    internal static FactsDeclaration? Read(
        Compilation compilation, List<ModelCandidate> models, List<DeclarationProblem> problems)
    {
        var attribute = DeclarationAttributes.Of(compilation, DeclarationAttributes.Facts).FirstOrDefault();
        if (attribute is null || attribute.TypeArg(0) is not INamedTypeSymbol facts) return null;
        var where = DeclarationLocation.Of(attribute);
        var issues = Issues(compilation, facts, models).ToList();
        problems.AddRange(issues.Select(
            i => DeclarationProblem.Of(DeclarationDiagnostics.FactsType, where, DeclaredTypes.Short(facts), i)));
        return issues.Count == 0 ? new FactsDeclaration(DeclaredTypes.Qualified(facts)) : null;
    }

    private static IEnumerable<string> Issues(
        Compilation compilation, INamedTypeSymbol facts, List<ModelCandidate> models)
    {
        if (!HasOf(compilation, facts))
            yield return "has no accessible static Of(HttpContext) that returns the facts type";
        foreach (var model in models)
        {
            var member = DeclaredTypes.Pascal(model.Model.Token);
            var type = DeclaredTypes.NullableOf(compilation, model.Id);
            if (!HasMember(compilation, facts, member, type))
                yield return "has no settable member '" + member + "' of type '" + DeclaredTypes.Short(type)
                    + "' for the model '" + model.Model.Token + "'";
        }
    }

    private static bool HasOf(Compilation compilation, INamedTypeSymbol facts) =>
        DeclaredTypes.Members(facts, "Of").OfType<IMethodSymbol>().Any(m =>
            m.IsStatic && m.Parameters.Length == 1 && m.Parameters[0].Type is INamedTypeSymbol parameter
            && SymbolNames.MetadataName(parameter) == "Microsoft.AspNetCore.Http.HttpContext"
            && compilation.IsSymbolAccessibleWithin(m, compilation.Assembly)
            && DeclaredTypes.Same(m.ReturnType, facts));

    private static bool HasMember(Compilation compilation, INamedTypeSymbol facts, string member, ITypeSymbol type) =>
        DeclaredTypes.Members(facts, member).Any(s => s switch
        {
            IPropertySymbol p => !p.IsStatic && DeclaredTypes.Same(p.Type, type)
                && p.SetMethod is { IsInitOnly: false } setter
                && compilation.IsSymbolAccessibleWithin(setter, compilation.Assembly),
            IFieldSymbol f => !f.IsStatic && !f.IsReadOnly && DeclaredTypes.Same(f.Type, type)
                && compilation.IsSymbolAccessibleWithin(f, compilation.Assembly),
            _ => false,
        });
}
