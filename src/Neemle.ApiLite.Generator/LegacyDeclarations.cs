using System.Collections.Immutable;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class LegacyDeclarations
{
    private const string OwnerAttribute = "Neemle.ApiLite.RequireTenantOwnerAttribute";
    private const string MemberAttribute = "Neemle.ApiLite.RequireTenantMemberAttribute";
    private const string OwnerOrPermissionAttribute = "Neemle.ApiLite.RequireTenantOwnerOrPermissionAttribute";
    private const string ScopeMutateAttribute = "Neemle.ApiLite.RequireScopeMutateAttribute";
    private const string IdType = "global::System.Guid";

    internal static ModelDeclarations Effective(ModelDeclarations declared, ApiLiteBindings bindings) =>
        declared.Equals(ModelDeclarations.Empty) ? Of(bindings) : WithRuntimeGates(declared, bindings);

    internal static ModelDeclarations Of(ApiLiteBindings bindings) =>
        new(
            [Model(bindings.TenantRouteToken, bindings, null), Model(bindings.ScopeRouteToken, bindings,
                bindings.TenantRouteToken)],
            RuntimeGates(bindings),
            null, null, EquatableArray<DeclarationProblem>.Empty);

    internal static bool IsRuntimeGate(string attribute) =>
        attribute is OwnerAttribute or MemberAttribute or OwnerOrPermissionAttribute or ScopeMutateAttribute;

    internal static bool GatesChildModel(string attribute) => attribute == ScopeMutateAttribute;

    internal static bool Owner(EquatableArray<GateUse> gates) => gates.Any(g => g.Attribute == OwnerAttribute);

    internal static bool Member(EquatableArray<GateUse> gates) => gates.Any(g => g.Attribute == MemberAttribute);

    internal static bool ScopeMutate(EquatableArray<GateUse> gates) =>
        gates.Any(g => g.Attribute == ScopeMutateAttribute);

    internal static string? OwnerOrPermission(EquatableArray<GateUse> gates) =>
        gates.FirstOrDefault(g => g.Attribute == OwnerOrPermissionAttribute)?.Argument;

    private static ModelDeclarations WithRuntimeGates(ModelDeclarations declared, ApiLiteBindings bindings) =>
        declared with
        {
            Gates = declared.Gates
                .Concat(RuntimeGates(bindings).Where(g => declared.Gates.All(own => own.Attribute != g.Attribute)))
                .ToImmutableArray(),
        };

    private static EquatableArray<GateDeclaration> RuntimeGates(ApiLiteBindings bindings) =>
    [
        new GateDeclaration(OwnerAttribute, bindings.TenantRouteToken, "", false),
        new GateDeclaration(MemberAttribute, bindings.TenantRouteToken, "", false),
        new GateDeclaration(OwnerOrPermissionAttribute, bindings.TenantRouteToken, "", true),
        new GateDeclaration(ScopeMutateAttribute, bindings.ScopeRouteToken, "", false),
    ];

    private static ModelDeclaration Model(string token, ApiLiteBindings bindings, string? parent) =>
        new(token, IdType, bindings.TenantAccess, parent, new ModelMethods(null, null, null, null));
}
