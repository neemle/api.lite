namespace Neemle.ApiLite;

internal static class OperationVerb
{
    internal static bool Is(string name) =>
        name is "get" or "put" or "post" or "delete" or "options" or "head" or "patch" or "trace";
}
