namespace Neemle.ApiLite.Generator;

// Reference: the parameter's type is a reference type (a text id), so the default passed for it is null-forgiven.
internal sealed record AuditParameter(string Name, AuditParameterKind Kind, string? Model, bool Reference = false);
