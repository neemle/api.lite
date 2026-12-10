namespace Neemle.ApiLite;

// The caller of an MCP request. UserId is the subject as a string, as it always was. Principal is the principal the
// provider chain (or the host's legacy IAuthenticator, as the "bearer" provider) authenticated; it is null for an
// anonymous caller, for a caller built without one, and for a legacy user id that is blank (a principal has a subject).
public sealed record McpCaller(string? UserId, AuthPrincipal? Principal = null);
