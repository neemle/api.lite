using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class AuditReader
{
    private static readonly (string Name, AuditParameterKind Kind)[] Fixed =
    [
        ("actor", AuditParameterKind.Actor),
        ("entityType", AuditParameterKind.EntityType),
        ("entityId", AuditParameterKind.EntityId),
        ("attempted", AuditParameterKind.Attempted),
    ];

    internal static AuditDeclaration? Read(
        Compilation compilation, List<ModelCandidate> models, List<DeclarationProblem> problems)
    {
        var attribute = DeclarationAttributes.Of(compilation, DeclarationAttributes.DenialAudit).FirstOrDefault();
        if (attribute is null || attribute.TypeArg(0) is not INamedTypeSymbol service) return null;
        var method = attribute.Text(1) ?? "";
        var binding = Bind(compilation, service, method, models);
        var where = DeclarationLocation.Of(attribute);
        problems.AddRange(binding.Issues.Select(i => DeclarationProblem.Of(
            DeclarationDiagnostics.AuditMethod, where, method, DeclaredTypes.Short(service), i)));
        return binding.Issues.Count == 0
            ? new AuditDeclaration(DeclaredTypes.Qualified(service), method, binding.Parameters)
            : null;
    }

    private static AuditBinding Bind(
        Compilation compilation, INamedTypeSymbol service, string name, List<ModelCandidate> models)
    {
        var named = HostMethods.Named(service, name).ToList();
        if (named.Count == 0) return AuditBinding.Refused("is not declared on the service");
        var eligible = named.Where(m => Eligible(compilation, m)).ToList();
        if (eligible.Count == 0) return AuditBinding.Refused("is not an accessible instance method that returns Task");
        var bindings = eligible.Select(m => Parameters(compilation, m, models)).ToList();
        return bindings.FirstOrDefault(b => b.Issues.Count == 0) ?? bindings[0];
    }

    private static bool Eligible(Compilation compilation, IMethodSymbol method) =>
        !method.IsStatic
        && method.TypeParameters.Length == 0
        && compilation.IsSymbolAccessibleWithin(method, compilation.Assembly)
        && DeclaredTypes.Same(method.ReturnType, HostShapes.Task(compilation));

    private static AuditBinding Parameters(Compilation compilation, IMethodSymbol method, List<ModelCandidate> models)
    {
        var parameters = new List<AuditParameter>();
        var issues = new List<string>();
        foreach (var parameter in method.Parameters)
        {
            if (Slot(compilation, parameter.Name, models) is not { } slot)
            {
                var tokens = string.Join(", ", models.Select(m => m.Model.Token));
                issues.Add("has the parameter '" + parameter.Name + "', which is none of actor, entityType, "
                    + "entityId, attempted or a model token (" + tokens + ")");
                continue;
            }

            parameters.Add(new AuditParameter(parameter.Name, slot.Kind, slot.Model, slot.Type.IsReferenceType
                && slot.Kind == AuditParameterKind.Model));
            if (parameter.RefKind != RefKind.None || !DeclaredTypes.Same(parameter.Type, slot.Type))
                issues.Add("has the parameter '" + parameter.Name + "' of type '" + DeclaredTypes.Short(parameter.Type)
                    + "' where a by-value '" + DeclaredTypes.Short(slot.Type) + "' is required");
        }

        issues.AddRange(Fixed.Where(f => parameters.All(p => p.Name != f.Name))
            .Select(f => "lacks the required parameter '" + f.Name + "'"));
        return new AuditBinding(parameters.ToImmutableArray(), issues);
    }

    private static (AuditParameterKind Kind, string? Model, ITypeSymbol Type)? Slot(
        Compilation compilation, string name, List<ModelCandidate> models)
    {
        foreach (var (fixedName, kind) in Fixed)
            if (fixedName == name)
                return (kind, null, (kind is AuditParameterKind.Actor or AuditParameterKind.EntityId)
                    ? HostShapes.Guid(compilation)
                    : HostShapes.Special(compilation, SpecialType.System_String));
        return models.FirstOrDefault(m => m.Model.Token == name) is { } model
            ? (AuditParameterKind.Model, model.Model.Token, model.Id)
            : null;
    }
}
