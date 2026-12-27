using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal static class WireText
{
    internal const string LegacyEra = "legacy";
    internal const string ModernEra = "modern";
    internal const string ToolsList = """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""";
    internal const string MetadataParameter =
        "resource_metadata=\"https://api.example/.well-known/oauth-protected-resource/mcp\"";

    internal static IEnumerable<string> HeaderLines(IHeaderDictionary headers) =>
        headers.Select(h => h.Key + ": " + h.Value);
}
