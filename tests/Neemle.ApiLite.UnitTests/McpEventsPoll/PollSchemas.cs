namespace Neemle.ApiLite.Tests;

internal static class PollSchemas
{
    internal static string Nested(int levels) =>
        string.Concat(Enumerable.Repeat("{\"a\":", levels - 1)) + "{}" + new string('}', levels - 1);
}
