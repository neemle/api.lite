using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatQueryDescriptorTests
{
    private static PatAuthenticationProvider Pat(PatOptions options) => new(PatLookups.Accepting().Ask, options);

    private static string Declared(PatAuthenticationProvider provider)
    {
        var document = Document(Rest(provider), Operation("/a", Marker));
        Assert.Empty(OpenApiValidator.Validate(document).Errors);
        return Schemes(document);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] with the option off the descriptor does not say apiKey in query")]
    [InlineData(null)]
    [InlineData("X-Pat")]
    public void The_default_descriptor_is_not_in_the_query(string? header)
    {
        var scheme = Pat(new PatOptions { HeaderName = header }).Descriptor.SecurityScheme;

        Assert.NotEqual(AuthParameterLocation.Query, scheme.Location);
        Assert.NotEqual("access_token", scheme.ParameterName);
    }

    [Theory(DisplayName = "[UC-031] [APIL-159 AC1] with the option on the descriptor is apiKey in query access_token, "
        + "also when a named header is configured")]
    [InlineData(null)]
    [InlineData("X-Pat")]
    public void The_query_descriptor_is_an_api_key_in_the_query(string? header)
    {
        var scheme = Pat(PatQueryKit.On(header)).Descriptor.SecurityScheme;

        Assert.Equal(AuthSchemeKind.ApiKey, scheme.Kind);
        Assert.Equal(AuthParameterLocation.Query, scheme.Location);
        Assert.Equal("access_token", scheme.ParameterName);
    }

    [Theory(DisplayName = "[UC-030] [APIL-159 AC1] the query descriptor passes the OpenAPI writer and the independent "
        + "validator, with and without a named header")]
    [InlineData(null)]
    [InlineData("X-Pat")]
    public void The_query_descriptor_is_a_valid_declaration(string? header)
    {
        var provider = Pat(new PatOptions { Name = "tokens", AllowQueryToken = true, HeaderName = header });

        Assert.Equal("""{"tokens":{"type":"apiKey","name":"access_token","in":"query"}}""", Declared(provider));
        Assert.Equal("tokens", provider.Descriptor.Name);
    }
}
