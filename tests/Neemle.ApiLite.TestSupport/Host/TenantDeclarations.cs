namespace Neemle.ApiLite.Tests;

internal static class TenantDeclarations
{
    internal static readonly string Access = Declare("Neemle.ApiLite.ITenantAccess", "");

    internal static readonly string Owning = Declare(
        "Neemle.ApiLite.Tests.TenantAccessHost",
        """
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerAttribute), Model = "tenantId",
            Method = nameof(TenantHost.TenantOwner))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerOrPermissionAttribute), Model = "tenantId",
            Method = nameof(TenantHost.TenantOwnerOrPermission))]
        """);

    internal const string DenialAudit =
        "[assembly: Neemle.ApiLite.Declarations.ApiLiteDenialAudit(typeof(Neemle.ApiLite.IPermissionDenialAudit), "
        + "nameof(Neemle.ApiLite.IPermissionDenialAudit.Record))]\n";

    private static string Declare(string host, string ownerGates) =>
        "using Neemle.ApiLite.Declarations;\nusing TenantHost = global::" + host + ";\n\n" + """
        [assembly: ApiLiteModel("tenantId", typeof(System.Guid), typeof(TenantHost),
            Reach = nameof(TenantHost.CanAccessTenant))]
        [assembly: ApiLiteModel("scopeId", typeof(System.Guid), typeof(TenantHost),
            Reach = nameof(TenantHost.CanAccessScope), Parent = "tenantId",
            ParentOf = nameof(TenantHost.ScopeTenantId))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantMemberAttribute), Model = "tenantId",
            Method = nameof(TenantHost.IsTenantMember))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireScopeMutateAttribute), Model = "scopeId",
            Method = nameof(TenantHost.CanMutateScope))]
        [assembly: ApiLiteFacts(typeof(Neemle.ApiLite.RequestFacts))]

        """ + ownerGates + "\n";
}
