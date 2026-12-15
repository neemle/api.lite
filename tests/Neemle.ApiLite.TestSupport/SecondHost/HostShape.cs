namespace Neemle.ApiLite.Tests;

internal sealed record HostShape(
    string Key,
    string Root,
    string Child,
    string Access,
    string Facts,
    string Audit,
    string Stage,
    string Authorizer,
    string RootGate,
    string ChildGate,
    string ReachRoot,
    string ReachChild,
    string GateRoot,
    string GateChild,
    string ParentOfChild,
    string PermissionRoot,
    string RootFact,
    string ChildFact,
    string KeyToken,
    string ReachKey,
    string ParentOfKey,
    string KeyFact)
{
    internal static readonly HostShape LeaseVibe = new(
        "Lv", "tenantId", "scopeId", "LvAccess", "LvFacts", "LvAudit", "LvStage", "LvAuthorizer",
        "LvOwner", "LvMutate", "CanAccessTenant", "CanAccessScope", "TenantOwner", "CanMutateScope",
        "ScopeTenantId", "TenantPermission", "TenantId", "ScopeId", "", "", "", "");

    internal static readonly HostShape OrgProject = new(
        "Corp", "orgId", "projectId", "CorpAccess", "CorpFacts", "CorpAudit", "CorpStage", "CorpAuthorizer",
        "OrgAdmin", "ProjectEdit", "OrgReach", "ProjectReach", "OrgAdminCheck", "ProjectEditCheck",
        "OrgOfProject", "OrgPermission", "OrgId", "ProjectId", "repoKey", "RepoReach", "OrgOfRepo", "RepoKey");

    internal static HostShape Named(string key) => key switch
    {
        "lv" => LeaseVibe,
        "org" => OrgProject,
        _ => throw new ArgumentException("no host shape of that name: " + key, nameof(key)),
    };

    internal IEnumerable<(string Value, string Name)> Pairs() =>
        typeof(HostShape).GetProperties()
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => ((string)p.GetValue(this)!, p.Name))
            .Where(pair => pair.Item1.Length > 0);
}
