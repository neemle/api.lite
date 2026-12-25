namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class McpCallBody
{
    internal static string Of(string tool, string arguments = "{}") =>
        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":" + arguments + "}}";
}
