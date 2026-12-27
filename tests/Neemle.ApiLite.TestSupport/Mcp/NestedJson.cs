namespace Neemle.ApiLite.Tests;

internal static class NestedJson
{
    internal static string Objects(int levels) =>
        string.Concat(Enumerable.Repeat("{\"a\":", levels - 1)) + "{}" + new string('}', levels - 1);

    internal static string Arrays(int levels) =>
        "{\"a\":" + new string('[', levels - 1) + new string(']', levels - 1) + "}";
}
