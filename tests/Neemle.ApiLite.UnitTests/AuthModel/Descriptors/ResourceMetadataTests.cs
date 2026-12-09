using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ResourceMetadataTests
{
    [Theory(DisplayName = "[UC-030] an authorization server that is not an issuer URL is refused")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/auth")]
    [InlineData("as.example")]
    [InlineData("https://user@as.example")]
    [InlineData("https://user:pw@as.example/auth")]
    [InlineData("https://@as.example")]
    [InlineData("https://as.example/auth#part")]
    [InlineData("https://as.example#")]
    [InlineData("https:///auth")]
    [InlineData("https://as.example:port")]
    [InlineData(" https://as.example")]
    [InlineData("https://as.example/a b")]
    [InlineData("https://as.example\\@other.example")]
    [InlineData("https://as.éxample")]
    [InlineData("http://as.example")]
    [InlineData("http://keycloak:8080")]
    [InlineData("http://loopback:8080")]
    [InlineData("http://localhost.example")]
    [InlineData("https://as.example?x=1")]
    [InlineData("https://as.example/auth?")]
    [InlineData("https://as.example/auth?for=a@b")]
    public void A_malformed_authorization_server_is_refused(string? url)
    {
        var refusal = Assert.Throws<ArgumentException>(() => new ResourceMetadata
        {
            AuthorizationServers = ["https://one.example", "https://two.example", url!],
        });

        Assert.Equal("AuthorizationServers", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] an https URL, or http on a loopback host, is accepted as an authorization server")]
    [InlineData("https://as.example")]
    [InlineData("HTTPS://as.example")]
    [InlineData("https://as.example:8443/realms/main")]
    [InlineData("http://localhost:8080")]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("http://[::1]/auth")]
    [InlineData("https://[::1]/auth")]
    [InlineData("https://as.example/@issuer")]
    public void An_absolute_authorization_server_is_accepted(string url)
    {
        var metadata = new ResourceMetadata { AuthorizationServers = [url] };

        Assert.Equal([url], metadata.AuthorizationServers);
    }

    [Theory(DisplayName = "[UC-030] a supported scope that is empty or has a space is refused")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("read write")]
    [InlineData("read ")]
    [InlineData("a\"b")]
    public void A_malformed_supported_scope_is_refused(string? scope)
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => new ResourceMetadata { ScopesSupported = ["read", "write", scope!] });

        Assert.Equal("ScopesSupported", refusal.ParamName);
    }

    [Fact(DisplayName = "[UC-030] resource metadata with nothing set has empty read-only lists")]
    public void Empty_resource_metadata_has_empty_lists()
    {
        var metadata = new ResourceMetadata();

        Assert.Empty(metadata.AuthorizationServers);
        Assert.Empty(metadata.ScopesSupported);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)metadata.AuthorizationServers).Add("x"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)metadata.ScopesSupported).Add("x"));
    }

    [Fact(DisplayName = "[UC-030] the lists of resource metadata are private read-only copies in order")]
    public void The_lists_are_private_copies()
    {
        var servers = new[] { "https://c.example", "https://a.example", "https://b.example" };
        var scopes = new List<string> { "write", "read", "admin:all" };
        var metadata = new ResourceMetadata { AuthorizationServers = servers, ScopesSupported = scopes };

        servers[0] = "changed";
        scopes[1] = "changed";
        scopes.Add("extra");

        Assert.Equal(
            ["https://c.example", "https://a.example", "https://b.example"], metadata.AuthorizationServers);
        Assert.Equal(["write", "read", "admin:all"], metadata.ScopesSupported);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)metadata.AuthorizationServers)[0] = "x");
        Assert.Throws<NotSupportedException>(() => ((IList<string>)metadata.ScopesSupported).Clear());
    }

    [Fact(DisplayName = "[UC-030] a null list of resource metadata is refused")]
    public void A_null_list_is_refused()
    {
        var servers = Assert.Throws<ArgumentNullException>(
            () => new ResourceMetadata { AuthorizationServers = null! });
        var scopes = Assert.Throws<ArgumentNullException>(() => new ResourceMetadata { ScopesSupported = null! });

        Assert.Equal("AuthorizationServers", servers.ParamName);
        Assert.Equal("ScopesSupported", scopes.ParamName);
    }
}
