using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class GateReader
{
    internal static List<GateDeclaration> Read(
        Compilation compilation, List<ModelCandidate> models, HashSet<string> declared,
        List<DeclarationProblem> problems)
    {
        var gates = new List<GateDeclaration>();
        foreach (var group in Candidates(compilation).GroupBy(g => g.Name, StringComparer.Ordinal))
        {
            var members = group.ToList();
            if (members.Count > 1)
                problems.Add(DeclarationProblem.Of(
                    DeclarationDiagnostics.DuplicateDeclaration, members[1].Where, "gate", group.Key, "ApiLiteGate"));
            else if (!Generic(members[0], problems)
                && Settled(members[0], models, declared, compilation, problems) is { } gate)
                gates.Add(gate);
        }

        return gates;
    }

    private static bool Generic(GateCandidate gate, List<DeclarationProblem> problems)
    {
        if (!gate.Host.IsGenericType) return false;
        problems.Add(DeclarationProblem.Of(
            DeclarationDiagnostics.HostMethod, gate.Where, "The attribute", "gate '" + gate.Name + "'",
            "a gate attribute class is not generic, its type arguments never reach the gate method"));
        return true;
    }

    private static List<GateCandidate> Candidates(Compilation compilation)
    {
        var candidates = new List<GateCandidate>();
        foreach (var attribute in DeclarationAttributes.Of(compilation, DeclarationAttributes.Gate))
            if (attribute.TypeArg(0) is INamedTypeSymbol host)
                candidates.Add(new GateCandidate(
                    SymbolNames.MetadataName(host), host, attribute, DeclarationLocation.Of(attribute)));
        return candidates;
    }

    private static GateDeclaration? Settled(
        GateCandidate gate, List<ModelCandidate> models, HashSet<string> declared, Compilation compilation,
        List<DeclarationProblem> problems)
    {
        var token = gate.Attribute.Named("Model") ?? "";
        if (!declared.Contains(token))
        {
            problems.Add(DeclarationProblem.Of(
                DeclarationDiagnostics.UnknownModel, gate.Where, "The Model of gate '" + gate.Name + "'", token));
            return null;
        }

        if (models.FirstOrDefault(m => m.Model.Token == token) is not { } model) return null;
        var method = gate.Attribute.Named("Method") ?? "";
        var takesArgument = TakesArgument(gate.Host);
        var text = HostMethods.Check(
            compilation, model.Service, method, HostShapes.Gate(compilation, model.Id, takesArgument));
        if (text is null) return new GateDeclaration(gate.Name, token, method, takesArgument);
        problems.Add(DeclarationProblem.Of(
            DeclarationDiagnostics.HostMethod, gate.Where, "Method", "gate '" + gate.Name + "'", text));
        return null;
    }

    private static bool TakesArgument(INamedTypeSymbol attribute) =>
        attribute.InstanceConstructors.Any(c =>
            c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 1
            && c.Parameters[0].Type.SpecialType == SpecialType.System_String);
}
