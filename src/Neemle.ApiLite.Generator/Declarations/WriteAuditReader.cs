using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class WriteAuditReader
{
    private sealed record Binding(EquatableArray<WriteAuditParameter> Parameters, IReadOnlyList<string> Issues);

    private static readonly (string Name, WriteAuditParameterKind Kind)[] Fixed =
    [
        ("actor", WriteAuditParameterKind.Actor),
        ("entityType", WriteAuditParameterKind.EntityType),
        ("entityId", WriteAuditParameterKind.EntityId),
        ("action", WriteAuditParameterKind.Action),
    ];

    internal static WriteAuditDeclaration? Read(
        Compilation compilation, List<ModelCandidate> models, List<DeclarationProblem> problems)
    {
        var attribute = DeclarationAttributes.Of(compilation, DeclarationAttributes.WriteAudit).FirstOrDefault();
        if (attribute is null || attribute.TypeArg(0) is not INamedTypeSymbol service) return null;
        var method = attribute.Text(1) ?? "";
        var binding = Bind(compilation, service, method, models);
        var where = DeclarationLocation.Of(attribute);
        problems.AddRange(binding.Issues.Select(i => DeclarationProblem.Of(
            DeclarationDiagnostics.WriteAuditMethod, where, method, DeclaredTypes.Short(service), i)));
        return binding.Issues.Count == 0
            ? new WriteAuditDeclaration(DeclaredTypes.Qualified(service), method, binding.Parameters)
            : null;
    }

    private static Binding Bind(
        Compilation compilation, INamedTypeSymbol service, string name, List<ModelCandidate> models)
    {
        var named = HostMethods.Named(service, name).ToList();
        if (named.Count == 0) return Refused("is not declared on the service");
        var eligible = named.Where(m => Eligible(compilation, m)).ToList();
        if (eligible.Count == 0) return Refused("is not an accessible instance method that returns Task");
        var bindings = eligible.Select(m => Parameters(compilation, m, models)).ToList();
        return bindings.FirstOrDefault(b => b.Issues.Count == 0) ?? bindings[0];
    }

    private static Binding Refused(string issue) => new(EquatableArray<WriteAuditParameter>.Empty, [issue]);

    private static bool Eligible(Compilation compilation, IMethodSymbol method) =>
        !method.IsStatic
        && method.TypeParameters.Length == 0
        && compilation.IsSymbolAccessibleWithin(method, compilation.Assembly)
        && DeclaredTypes.Same(method.ReturnType, HostShapes.Task(compilation));

    private static Binding Parameters(Compilation compilation, IMethodSymbol method, List<ModelCandidate> models)
    {
        var parameters = new List<WriteAuditParameter>();
        var issues = new List<string>();
        foreach (var parameter in method.Parameters)
        {
            if (Slot(compilation, parameter.Name, models) is not { } slot)
            {
                var tokens = string.Join(", ", models.Select(m => m.Model.Token));
                issues.Add("has the parameter '" + parameter.Name + "', which is none of actor, entityType, "
                    + "entityId, action or a model token (" + tokens + ")");
                continue;
            }

            parameters.Add(new WriteAuditParameter(parameter.Name, slot.Kind, slot.Model));
            if (parameter.RefKind != RefKind.None || !DeclaredTypes.Same(parameter.Type, slot.Type))
                issues.Add("has the parameter '" + parameter.Name + "' of type '" + DeclaredTypes.Short(parameter.Type)
                    + "' where a by-value '" + DeclaredTypes.Short(slot.Type) + "' is required");
        }

        issues.AddRange(Fixed.Where(f => parameters.All(p => p.Name != f.Name))
            .Select(f => "lacks the required parameter '" + f.Name + "'"));
        return new Binding(parameters.ToImmutableArray(), issues);
    }

    private static (WriteAuditParameterKind Kind, string? Model, ITypeSymbol Type)? Slot(
        Compilation compilation, string name, List<ModelCandidate> models)
    {
        foreach (var (fixedName, kind) in Fixed)
            if (fixedName == name)
                return (kind, null, (kind is WriteAuditParameterKind.Actor or WriteAuditParameterKind.EntityId)
                    ? HostShapes.Guid(compilation)
                    : HostShapes.Special(compilation, SpecialType.System_String));
        return models.FirstOrDefault(m => m.Model.Token == name) is { } model
            ? (WriteAuditParameterKind.Model, model.Model.Token, model.Id)
            : null;
    }
}
