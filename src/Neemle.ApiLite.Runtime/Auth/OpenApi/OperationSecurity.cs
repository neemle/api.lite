namespace Neemle.ApiLite;

internal readonly record struct OperationSecurity(string Path, string Method, int Start, int Length);
