using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.MetadataProviders;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpResourceMetadataDocumentTests
{
    private const string Resource = "https://api.example/mcp";
    private const string Start = """{"resource":"https://api.example/mcp",""";
    private const string End = """
        "bearer_methods_supported":["header"]}
        """;

    [Fact(DisplayName = "[UC-032] [APIL-139 AC1 AC9] the document is the golden JSON of the RFC 9728 members")]
    public void The_golden_document()
    {
        var oauth = OAuth2(Metadata(["https://as.example"], ["read", "write"]));

        Assert.Equal(
            Start + """
                "authorization_servers":["https://as.example"],"scopes_supported":["read","write"],
                """ + End,
            Written(oauth));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC13] without ResourceMetadata there is no authorization_servers, no "
        + "flow URL is copied, and the flow scopes are listed in ordinal order")]
    public void No_metadata_lists_the_flow_scopes()
    {
        var flow = new OAuthFlow(
            OAuthFlowKind.AuthorizationCode, "https://as.example/authorize", "https://as.example/token",
            Scopes("b", "a", "B"));

        Assert.Equal(Start + """
            "scopes_supported":["B","a","b"],
            """ + End, Written(OAuth2(flows: flow)));
    }

    [Theory(DisplayName = "[UC-032] [APIL-139 AC13] an empty list is left out, never written as []")]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_lists_are_left_out(bool withEmptyMetadata)
    {
        var descriptor = withEmptyMetadata ? Bearer(Metadata()) : OpenId();

        Assert.Equal(Start + End, Written(descriptor));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC14] each value once, in first-seen order: metadata scopes, then the "
        + "flows in list order, provider by provider")]
    public void Values_are_written_once_in_first_seen_order()
    {
        var first = OAuth2(
            Metadata(["https://one.example", "https://one.example", "https://two.example"], ["z", "a", "z"]),
            "first",
            Client("y", "x", "a"),
            new OAuthFlow(OAuthFlowKind.Implicit, "https://as.example/authorize", null, Scopes("x", "w")));
        var second = Bearer(Metadata(["https://two.example", "https://three.example"], ["c", "a", "Z"]), "second");

        Assert.Equal(
            Start + """
                "authorization_servers":["https://one.example","https://two.example","https://three.example"],
                """ + """
                "scopes_supported":["z","a","x","y","w","c","Z"],
                """ + End,
            Written(first, second));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC9] a value the encoder escapes reads back as itself")]
    public void Escaped_values_read_back()
    {
        var written = Written(Bearer(Metadata(scopes: ["a+b", "<c>&'`"])));

        using var document = JsonDocument.Parse(written);

        Assert.Equal(
            ["a+b", "<c>&'`"],
            document.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(s => s.GetString()!));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139] offline_access is left out of scopes_supported, every other scope stays "
        + "once and in its order")]
    public void Offline_access_is_not_advertised()
    {
        var first = OAuth2(
            Metadata(scopes: ["read", "offline_access", "write"]), "first", Client("offline_access", "profile"));
        var second = Bearer(Metadata(scopes: ["offline_access", "admin", "read"]), "second");

        Assert.Equal(Start + """
            "scopes_supported":["read","write","profile","admin"],
            """ + End, Written(first, second));
    }

    [Theory(DisplayName = "[UC-032] [APIL-139 AC13] when offline_access is the only declared scope, scopes_supported "
        + "is left out, never written as []")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Only_offline_access_leaves_no_member(bool inMetadata, bool inFlow)
    {
        var metadata = Metadata(scopes: inMetadata ? ["offline_access"] : []);
        var descriptor = OAuth2(metadata, flows: inFlow ? Client("offline_access") : Client());

        Assert.Equal(Start + End, Written(descriptor, Bearer(metadata, "second")));
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC13 AC18] without ResourceMetadata the flow scopes are listed, "
        + "offline_access excepted")]
    public void No_metadata_still_leaves_out_offline_access()
    {
        var written = Written(OAuth2(flows: Client("read", "offline_access")));

        Assert.Equal(Start + """
            "scopes_supported":["read"],
            """ + End, written);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139] a scope that only resembles offline_access is advertised")]
    public void Look_alike_scopes_stay()
    {
        var written = Written(Bearer(Metadata(scopes: ["Offline_Access", "offline_access.read", "offline"])));

        Assert.Equal(Start + """
            "scopes_supported":["Offline_Access","offline_access.read","offline"],
            """ + End, written);
    }

    private static string Written(params AuthSchemeDescriptor[] descriptors) =>
        Encoding.UTF8.GetString(McpResourceMetadataDocument.Write(Resource, descriptors));
}
