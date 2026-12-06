namespace Neemle.ApiLite;

// What McpPermission.AskAsync found: every question passed, or the tenant of the question that was refused (null when
// the call was refused for an empty tenant id before anything was asked).
public readonly record struct McpPermissionAnswer(bool Allowed, Guid? Tenant);
