using System.Reflection;

namespace Neemle.ApiLite.Tests;

internal sealed class HostShape
{
    internal required string Key { get; init; }
    internal required string Root { get; init; }
    internal required string Child { get; init; }
    internal required string Access { get; init; }
    internal required string Facts { get; init; }
    internal required string Audit { get; init; }
    internal required string Stage { get; init; }
    internal required string Authorizer { get; init; }
    internal required string RootGate { get; init; }
    internal required string ChildGate { get; init; }
    internal required string ReachRoot { get; init; }
    internal required string ReachChild { get; init; }
    internal required string GateRoot { get; init; }
    internal required string GateChild { get; init; }
    internal required string ParentOfChild { get; init; }
    internal required string PermissionRoot { get; init; }
    internal required string RootFact { get; init; }
    internal required string ChildFact { get; init; }
    internal required string KeyToken { get; init; }
    internal required string ReachKey { get; init; }
    internal required string ParentOfKey { get; init; }
    internal required string KeyFact { get; init; }

    internal static readonly HostShape LeaseVibe = new()
    {
        Key = "Lv",
        Root = "tenantId",
        Child = "scopeId",
        Access = "LvAccess",
        Facts = "LvFacts",
        Audit = "LvAudit",
        Stage = "LvStage",
        Authorizer = "LvAuthorizer",
        RootGate = "LvOwner",
        ChildGate = "LvMutate",
        ReachRoot = "CanAccessTenant",
        ReachChild = "CanAccessScope",
        GateRoot = "TenantOwner",
        GateChild = "CanMutateScope",
        ParentOfChild = "ScopeTenantId",
        PermissionRoot = "TenantPermission",
        RootFact = "TenantId",
        ChildFact = "ScopeId",
        KeyToken = "",
        ReachKey = "",
        ParentOfKey = "",
        KeyFact = "",
    };

    internal static readonly HostShape OrgProject = new()
    {
        Key = "Corp",
        Root = "orgId",
        Child = "projectId",
        Access = "CorpAccess",
        Facts = "CorpFacts",
        Audit = "CorpAudit",
        Stage = "CorpStage",
        Authorizer = "CorpAuthorizer",
        RootGate = "OrgAdmin",
        ChildGate = "ProjectEdit",
        ReachRoot = "OrgReach",
        ReachChild = "ProjectReach",
        GateRoot = "OrgAdminCheck",
        GateChild = "ProjectEditCheck",
        ParentOfChild = "OrgOfProject",
        PermissionRoot = "OrgPermission",
        RootFact = "OrgId",
        ChildFact = "ProjectId",
        KeyToken = "repoKey",
        ReachKey = "RepoReach",
        ParentOfKey = "OrgOfRepo",
        KeyFact = "RepoKey",
    };

    internal static HostShape Named(string key) => key switch
    {
        "lv" => LeaseVibe,
        "org" => OrgProject,
        _ => throw new ArgumentException("no host shape of that name: " + key, nameof(key)),
    };

    internal IEnumerable<(string Value, string Name)> Pairs() =>
        typeof(HostShape).GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => ((string)p.GetValue(this)!, p.Name))
            .Where(pair => pair.Item1.Length > 0);
}
