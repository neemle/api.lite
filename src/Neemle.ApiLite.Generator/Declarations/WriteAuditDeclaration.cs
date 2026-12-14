namespace Neemle.ApiLite.Generator;

internal sealed record WriteAuditDeclaration(string Service, string Method, EquatableArray<WriteAuditParameter> Parameters);
