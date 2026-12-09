namespace Neemle.ApiLite.Generator;

internal sealed record AuditDeclaration(string Service, string Method, EquatableArray<AuditParameter> Parameters);
