using System.Buffers;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpResourceMetadataDocument
{
    private const string RefreshScope = "offline_access";

    internal static bool IsAdvertised(AuthSchemeDescriptor descriptor) =>
        descriptor
            is { Kind: AuthSchemeKind.OAuth2 or AuthSchemeKind.OpenIdConnect } or { ResourceMetadata: not null };

    internal static byte[] Write(string resource, IReadOnlyList<AuthSchemeDescriptor> descriptors)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("resource", resource);
            Member(json, "authorization_servers", descriptors.SelectMany(Servers));
            Member(json, "scopes_supported", descriptors.SelectMany(ScopesOf));
            Member(json, "bearer_methods_supported", ["header"]);
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static IEnumerable<string> Servers(AuthSchemeDescriptor descriptor) =>
        descriptor.ResourceMetadata is { } metadata ? metadata.AuthorizationServers : [];

    internal static IEnumerable<string> ScopesOf(AuthSchemeDescriptor descriptor)
    {
        IEnumerable<string> declared = descriptor.ResourceMetadata is { } metadata ? metadata.ScopesSupported : [];
        var flows = descriptor.SecurityScheme.Flows;
        return declared.Concat(flows.SelectMany(flow => flow.Scopes.Keys.Order(StringComparer.Ordinal)))
            .Where(scope => scope != RefreshScope);
    }

    internal static IEnumerable<string> Once(IEnumerable<string> values) => values.Distinct(StringComparer.Ordinal);

    private static void Member(Utf8JsonWriter json, string name, IEnumerable<string> values)
    {
        var once = Once(values).ToArray();
        if (once.Length == 0) return;
        json.WriteStartArray(name);
        foreach (var value in once) json.WriteStringValue(value);
        json.WriteEndArray();
    }
}
