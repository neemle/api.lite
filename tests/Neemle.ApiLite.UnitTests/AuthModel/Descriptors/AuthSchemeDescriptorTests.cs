using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthSchemeDescriptorTests
{
    private static readonly Dictionary<string, string> NoScopes = [];

    private static OpenApiSecuritySchemeObject Bearer() => OpenApiSecuritySchemeObject.Http("bearer");

    private static OAuthFlow Implicit() =>
        new(OAuthFlowKind.Implicit, "https://as.example/authorize", null, NoScopes);

    private static OAuthFlow Password() => new(OAuthFlowKind.Password, null, "https://as.example/token", NoScopes);

    private static OAuthFlow ClientCredentials() =>
        new(OAuthFlowKind.ClientCredentials, null, "https://as.example/token", NoScopes);

    [Theory(DisplayName = "[UC-030] a name outside the OpenAPI component names is refused")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("two words")]
    [InlineData("a/b")]
    [InlineData("café")]
    [InlineData("a:b")]
    [InlineData("name\n")]
    [InlineData("@name")]
    public void A_name_outside_the_component_names_is_refused(string? name)
    {
        var refusal = Assert.Throws<ArgumentException>(() => new AuthSchemeDescriptor(name!, Bearer()));

        Assert.Equal("name", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] a name with underscore, dot, hyphen, digits or mixed case is accepted")]
    [InlineData("bearer")]
    [InlineData("my_scheme")]
    [InlineData("api.v2")]
    [InlineData("x-pat")]
    [InlineData("OAuth2")]
    [InlineData("0")]
    public void A_component_name_is_accepted(string name)
    {
        Assert.Equal(name, new AuthSchemeDescriptor(name, Bearer()).Name);
    }

    [Fact(DisplayName = "[UC-030] a descriptor without a security scheme is refused")]
    public void A_missing_security_scheme_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new AuthSchemeDescriptor("bearer", null!));
    }

    [Theory(DisplayName = "[UC-030] an http scheme without a scheme token is refused")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Bearer token")]
    [InlineData("Bearer\r\n")]
    [InlineData("béarer")]
    public void An_http_scheme_without_a_scheme_is_refused(string? scheme)
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(() => OpenApiSecuritySchemeObject.Http(scheme!));

        Assert.Equal("scheme", refusal.ParamName);
    }

    [Fact(DisplayName = "[UC-030] an http scheme carries the scheme and the optional bearer format only")]
    public void An_http_scheme_carries_its_own_fields()
    {
        var descriptor = new AuthSchemeDescriptor("bearer", OpenApiSecuritySchemeObject.Http("bearer", "JWT"));

        Assert.Equal(AuthSchemeKind.Http, descriptor.Kind);
        Assert.Equal(AuthSchemeKind.Http, descriptor.SecurityScheme.Kind);
        Assert.Equal("bearer", descriptor.SecurityScheme.Scheme);
        Assert.Equal("JWT", descriptor.SecurityScheme.BearerFormat);
        Assert.Null(descriptor.SecurityScheme.Location);
        Assert.Null(descriptor.SecurityScheme.ParameterName);
        Assert.Empty(descriptor.SecurityScheme.Flows);
        Assert.Null(descriptor.SecurityScheme.OpenIdConnectUrl);
        Assert.Null(descriptor.ResourceMetadata);
        Assert.Null(Bearer().BearerFormat);
    }

    [Theory(DisplayName = "[UC-030] a blank bearer format is refused")]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_bearer_format_is_refused(string format)
    {
        var refusal = Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.Http("bearer", format));

        Assert.Equal("bearerFormat", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] a bearer format on a scheme other than bearer is refused")]
    [InlineData("basic")]
    [InlineData("digest")]
    public void A_bearer_format_on_another_scheme_is_refused(string scheme)
    {
        var refusal = Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.Http(scheme, "JWT"));

        Assert.Equal("bearerFormat", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] bearer in any case takes a format and another scheme is built without one")]
    [InlineData("Bearer", "JWT")]
    [InlineData("basic", null)]
    public void A_scheme_keeps_the_format_it_may_take(string scheme, string? format)
    {
        var built = OpenApiSecuritySchemeObject.Http(scheme, format);

        Assert.Equal(scheme, built.Scheme);
        Assert.Equal(format, built.BearerFormat);
    }

    [Theory(DisplayName = "[UC-030] a query parameter name with whitespace or a control character is refused")]
    [InlineData("a b")]
    [InlineData("api_key\n")]
    [InlineData("a\0b")]
    [InlineData("a\tb")]
    public void A_query_name_with_whitespace_or_control_is_refused(string name)
    {
        var refusal = Assert.Throws<ArgumentException>(
            () => OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Query, name));

        Assert.Equal("parameterName", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] an apiKey scheme without a parameter name is refused in every location")]
    [InlineData(AuthParameterLocation.Header, null)]
    [InlineData(AuthParameterLocation.Header, "")]
    [InlineData(AuthParameterLocation.Query, null)]
    [InlineData(AuthParameterLocation.Query, " ")]
    [InlineData(AuthParameterLocation.Cookie, "")]
    public void An_api_key_scheme_without_a_name_is_refused(AuthParameterLocation location, string? name)
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(
            () => OpenApiSecuritySchemeObject.ApiKey(location, name!));

        Assert.Equal("parameterName", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] an apiKey location outside header, query and cookie is refused")]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void An_undefined_location_is_refused(int location)
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => OpenApiSecuritySchemeObject.ApiKey((AuthParameterLocation)location, "X-Api"));

        Assert.Equal("location", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] a header or cookie name that is not an HTTP token is refused")]
    [InlineData(AuthParameterLocation.Header, "X Api")]
    [InlineData(AuthParameterLocation.Header, "X-Api\r\nSet-Cookie")]
    [InlineData(AuthParameterLocation.Header, "café")]
    [InlineData(AuthParameterLocation.Cookie, "a;b")]
    [InlineData(AuthParameterLocation.Cookie, "a=b")]
    public void A_header_or_cookie_name_must_be_a_token(AuthParameterLocation location, string name)
    {
        Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.ApiKey(location, name));
    }

    [Theory(DisplayName = "[UC-030] an apiKey scheme carries its location and parameter name only")]
    [InlineData(AuthParameterLocation.Header, "X-Api")]
    [InlineData(AuthParameterLocation.Query, "api[access]")]
    [InlineData(AuthParameterLocation.Cookie, "sid")]
    public void An_api_key_scheme_carries_its_own_fields(AuthParameterLocation location, string name)
    {
        var scheme = OpenApiSecuritySchemeObject.ApiKey(location, name);

        Assert.Equal(AuthSchemeKind.ApiKey, new AuthSchemeDescriptor("k", scheme).Kind);
        Assert.Equal(location, scheme.Location);
        Assert.Equal(name, scheme.ParameterName);
        Assert.Null(scheme.Scheme);
        Assert.Null(scheme.BearerFormat);
        Assert.Empty(scheme.Flows);
        Assert.Null(scheme.OpenIdConnectUrl);
    }

    [Fact(DisplayName = "[UC-030] an oauth2 scheme without a flow is refused")]
    public void An_oauth2_scheme_without_a_flow_is_refused()
    {
        var empty = Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.OAuth2([]));
        var absent = Assert.Throws<ArgumentNullException>(() => OpenApiSecuritySchemeObject.OAuth2(null!));

        Assert.Equal("flows", empty.ParamName);
        Assert.Equal("flows", absent.ParamName);
    }

    [Fact(DisplayName = "[UC-030] an oauth2 scheme with a null flow or two flows of one kind is refused")]
    public void An_oauth2_scheme_with_a_null_or_repeated_flow_is_refused()
    {
        Assert.Throws<ArgumentException>(
            () => OpenApiSecuritySchemeObject.OAuth2([Implicit(), Password(), null!]));
        Assert.Throws<ArgumentException>(
            () => OpenApiSecuritySchemeObject.OAuth2([Implicit(), Password(), Implicit()]));
    }

    [Fact(DisplayName = "[UC-030] an oauth2 scheme holds a private read-only copy of its flows in order")]
    public void An_oauth2_scheme_copies_its_flows()
    {
        OAuthFlow[] given = [Implicit(), Password(), ClientCredentials()];
        var source = new List<OAuthFlow>(given);
        var scheme = OpenApiSecuritySchemeObject.OAuth2(source);

        source[0] = Password();
        source.RemoveAt(2);

        Assert.Equal(AuthSchemeKind.OAuth2, new AuthSchemeDescriptor("o", scheme).Kind);
        Assert.Equal(given, scheme.Flows);
        Assert.Throws<NotSupportedException>(() => ((IList<OAuthFlow>)scheme.Flows)[1] = Implicit());
        Assert.Null(scheme.Scheme);
        Assert.Null(scheme.Location);
        Assert.Null(scheme.ParameterName);
        Assert.Null(scheme.OpenIdConnectUrl);
    }

    [Theory(DisplayName = "[UC-030] an openIdConnect URL that is not an absolute web URL is refused")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/.well-known/openid-configuration")]
    [InlineData(".well-known/openid-configuration")]
    [InlineData("//id.example/.well-known/openid-configuration")]
    [InlineData("id.example")]
    [InlineData("https:id.example")]
    [InlineData("https://")]
    [InlineData("file:///etc/openid")]
    [InlineData("ftp://id.example/openid")]
    [InlineData("https://user@id.example/openid")]
    [InlineData("https://id.example/openid#part")]
    public void A_relative_open_id_connect_url_is_refused(string? url)
    {
        var refusal = Assert.Throws<ArgumentException>(() => OpenApiSecuritySchemeObject.OpenIdConnect(url!));

        Assert.Equal("url", refusal.ParamName);
    }

    [Theory(DisplayName = "[UC-030] an openIdConnect scheme carries its absolute URL only")]
    [InlineData("https://id.example/.well-known/openid-configuration")]
    [InlineData("HTTPS://id.example/openid")]
    [InlineData("http://localhost:8080/openid")]
    [InlineData("https://id.example?for=a@b")]
    public void An_open_id_connect_scheme_carries_its_url(string url)
    {
        var scheme = OpenApiSecuritySchemeObject.OpenIdConnect(url);

        Assert.Equal(AuthSchemeKind.OpenIdConnect, new AuthSchemeDescriptor("oidc", scheme).Kind);
        Assert.Equal(url, scheme.OpenIdConnectUrl);
        Assert.Null(scheme.Scheme);
        Assert.Null(scheme.Location);
        Assert.Null(scheme.ParameterName);
        Assert.Empty(scheme.Flows);
    }

    [Fact(DisplayName = "[UC-030] resource metadata is accepted on a descriptor of every kind")]
    public void Resource_metadata_is_accepted_on_every_kind()
    {
        var metadata = new ResourceMetadata { AuthorizationServers = ["https://as.example"] };
        OpenApiSecuritySchemeObject[] schemes =
        [
            Bearer(),
            OpenApiSecuritySchemeObject.OAuth2([Implicit()]),
            OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Api"),
            OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example/openid"),
        ];

        Assert.All(schemes, scheme =>
        {
            var descriptor = new AuthSchemeDescriptor("n", scheme) { ResourceMetadata = metadata };
            Assert.Same(metadata, descriptor.ResourceMetadata);
        });
    }
}
