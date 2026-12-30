using System.Text;

namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class McpCallBody
{
    internal static HttpRequestMessage Post(string tool, string arguments = "{}") =>
        new(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(Of(tool, arguments), Encoding.UTF8, "application/json"),
        };

    internal static string Of(string tool, string arguments = "{}") => WithId("2", tool, arguments);

    // The same body under another request id, given as the JSON it is written as.
    internal static string WithId(string id, string tool, string arguments = "{}") =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":" + arguments + "}}";
}
