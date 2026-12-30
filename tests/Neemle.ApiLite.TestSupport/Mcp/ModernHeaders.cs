using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// The two headers a modern-era request of a test carries: the protocol version and the method.
internal static class ModernHeaders
{
    private const string Version = "MCP-Protocol-Version";
    private const string Method = "Mcp-Method";

    internal static void AddModern(this HttpRequestHeaders headers, string method, string version = "2026-07-28")
    {
        headers.Add(Version, version);
        headers.Add(Method, method);
    }

    internal static void SetModern(this IHeaderDictionary headers, string method, string version = "2026-07-28")
    {
        headers[Version] = version;
        headers[Method] = method;
    }
}
