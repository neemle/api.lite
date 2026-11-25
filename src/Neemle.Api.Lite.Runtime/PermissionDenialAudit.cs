namespace Neemle.Api.Lite;

public sealed record PermissionDenialAudit(
    Guid ActorUserId,
    Guid WorkspaceId,
    Guid? ProjectId,
    string EntityType,
    Guid EntityId,
    string Attempted);
