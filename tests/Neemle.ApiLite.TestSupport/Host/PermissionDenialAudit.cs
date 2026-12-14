namespace Neemle.ApiLite;

public sealed record PermissionDenialAudit(
    Guid ActorUserId,
    Guid TenantId,
    Guid? ScopeId,
    string EntityType,
    Guid EntityId,
    string Attempted);
