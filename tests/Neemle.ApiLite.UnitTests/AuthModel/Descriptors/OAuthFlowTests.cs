using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OAuthFlowTests
{
    private const string Authorize = "https://as.example/authorize";
    private const string Token = "https://as.example/token";

    private static OAuthFlow WithScopes(IReadOnlyDictionary<string, string> scopes) =>
        new(OAuthFlowKind.AuthorizationCode, Authorize, Token, scopes);

    [Theory(DisplayName = "[UC-030] a flow without a URL its kind requires is refused")]
    [InlineData(OAuthFlowKind.AuthorizationCode, null, Token, "authorizationUrl")]
    [InlineData(OAuthFlowKind.AuthorizationCode, "", Token, "authorizationUrl")]
    [InlineData(OAuthFlowKind.Implicit, null, null, "authorizationUrl")]
    [InlineData(OAuthFlowKind.AuthorizationCode, Authorize, null, "tokenUrl")]
    [InlineData(OAuthFlowKind.ClientCredentials, null, null, "tokenUrl")]
    [InlineData(OAuthFlowKind.Password, null, null, "tokenUrl")]
    [InlineData(OAuthFlowKind.Password, null, "", "tokenUrl")]
    public void A_missing_required_url_is_refused(
        OAuthFlowKind kind, string? authorizationUrl, string? tokenUrl, string parameter)
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => new OAuthFlow(kind, authorizationUrl, tokenUrl, new Dictionary<string, string>()));

        Assert.Equal(parameter, refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] a flow with a URL its kind does not take is refused")]
    [InlineData(OAuthFlowKind.Implicit, Authorize, Token, "tokenUrl")]
    [InlineData(OAuthFlowKind.ClientCredentials, Authorize, Token, "authorizationUrl")]
    [InlineData(OAuthFlowKind.Password, Authorize, Token, "authorizationUrl")]
    public void A_url_of_another_kind_is_refused(
        OAuthFlowKind kind, string? authorizationUrl, string? tokenUrl, string parameter)
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => new OAuthFlow(kind, authorizationUrl, tokenUrl, new Dictionary<string, string>()));

        Assert.Equal(parameter, refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] a flow URL that is relative or has userinfo or a fragment is refused")]
    [InlineData("/authorize", Token, "authorizationUrl")]
    [InlineData("https://user@as.example/authorize", Token, "authorizationUrl")]
    [InlineData(Authorize, "token", "tokenUrl")]
    [InlineData(Authorize, "https://as.example/token#x", "tokenUrl")]
    public void A_malformed_flow_url_is_refused(string authorizationUrl, string tokenUrl, string parameter)
    {
        var refusal = Assert.Throws<ArgumentException>(() => new OAuthFlow(
            OAuthFlowKind.AuthorizationCode, authorizationUrl, tokenUrl, new Dictionary<string, string>()));

        Assert.Equal(parameter, refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] each kind of flow is accepted with exactly the URLs it requires")]
    [InlineData(OAuthFlowKind.AuthorizationCode, Authorize, Token)]
    [InlineData(OAuthFlowKind.ClientCredentials, null, Token)]
    [InlineData(OAuthFlowKind.Implicit, Authorize, null)]
    [InlineData(OAuthFlowKind.Password, null, Token)]
    public void A_complete_flow_is_accepted(OAuthFlowKind kind, string? authorizationUrl, string? tokenUrl)
    {
        var flow = new OAuthFlow(kind, authorizationUrl, tokenUrl, new Dictionary<string, string>());

        Assert.Equal(kind, flow.Kind);
        Assert.Equal(authorizationUrl, flow.AuthorizationUrl);
        Assert.Equal(tokenUrl, flow.TokenUrl);
        Assert.Null(flow.RefreshUrl);
        Assert.Empty(flow.Scopes);
    }

    [Theory(DisplayName = "[UC-030] an undefined kind of flow is refused")]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-1)]
    public void An_undefined_kind_is_refused(int kind)
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => new OAuthFlow((OAuthFlowKind)kind, Authorize, Token, new Dictionary<string, string>()));

        Assert.Equal("kind", refusal.ParamName);
    }

    [Fact(DisplayName = "[UC-030] the refresh URL is optional and held to the same URL rule")]
    public void The_refresh_url_is_optional_and_checked()
    {
        var scopes = new Dictionary<string, string>();
        var flow = new OAuthFlow(OAuthFlowKind.Password, null, Token, scopes)
        {
            RefreshUrl = "https://as.example/refresh",
        };

        Assert.Equal("https://as.example/refresh", flow.RefreshUrl);
        Assert.Null(new OAuthFlow(OAuthFlowKind.Password, null, Token, scopes) { RefreshUrl = null }.RefreshUrl);
        var refusal = Assert.Throws<ArgumentException>(
            () => new OAuthFlow(OAuthFlowKind.Password, null, Token, scopes) { RefreshUrl = "/refresh" });
        Assert.Equal("RefreshUrl", refusal.ParamName);
    }

    [Fact(DisplayName = "[UC-030] the scopes of a flow are a private read-only copy")]
    public void The_scopes_are_a_private_copy()
    {
        var source = new Dictionary<string, string> { ["read"] = "Read", ["write"] = "Write", ["admin"] = "" };
        var flow = WithScopes(source);

        source["read"] = "changed";
        source["extra"] = "x";
        source.Remove("admin");

        Assert.Equal(3, flow.Scopes.Count);
        Assert.Equal("Read", flow.Scopes["read"]);
        Assert.Equal("Write", flow.Scopes["write"]);
        Assert.Equal("", flow.Scopes["admin"]);
        var cast = (IDictionary<string, string>)flow.Scopes;
        Assert.Throws<NotSupportedException>(() => cast["read"] = "changed");
        Assert.Throws<NotSupportedException>(() => cast.Remove("write"));
    }

    [Theory(DisplayName = "[UC-030] a scope name that is not an OAuth scope token is refused")]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    [InlineData("a\r\nb")]
    [InlineData("a\u007fb")]
    [InlineData("café")]
    public void A_malformed_scope_name_is_refused(string scope)
    {
        var source = new Dictionary<string, string> { ["read"] = "r", ["write"] = "w", [scope] = "x" };

        var refusal = Assert.Throws<ArgumentException>(() => WithScopes(source));

        Assert.Equal("scopes", refusal.ParamName);
    }

    [Fact(DisplayName = "[UC-030] a flow without a scope map or with a null description is refused")]
    public void A_missing_scope_map_or_description_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => WithScopes(null!));
        var source = new Dictionary<string, string> { ["read"] = "r", ["write"] = "w", ["admin"] = null! };
        Assert.Throws<ArgumentNullException>(() => WithScopes(source));
    }
}
