using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatDescriptorTests
{
    private static PatAuthenticationProvider Pat(PatOptions? options = null) =>
        new(PatLookups.Accepting().Ask, options);

    private static string Declared(PatAuthenticationProvider provider)
    {
        var document = Document(Rest(provider), Operation("/a", Marker));
        Assert.Empty(OpenApiValidator.Validate(document).Errors);
        return Schemes(document);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] by default the descriptor is http bearer with bearerFormat PAT")]
    public void The_default_descriptor_is_http_bearer()
    {
        var scheme = Pat().Descriptor.SecurityScheme;

        Assert.Equal(AuthSchemeKind.Http, Pat().Descriptor.Kind);
        Assert.Equal("bearer", scheme.Scheme);
        Assert.Equal("PAT", scheme.BearerFormat);
        Assert.Equal("pat", Pat().Descriptor.Name);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] with a named header the descriptor is apiKey in that header")]
    public void A_named_header_descriptor_is_an_api_key()
    {
        var scheme = Pat(new PatOptions { HeaderName = "X-Pat" }).Descriptor.SecurityScheme;

        Assert.Equal(AuthSchemeKind.ApiKey, scheme.Kind);
        Assert.Equal(AuthParameterLocation.Header, scheme.Location);
        Assert.Equal("X-Pat", scheme.ParameterName);
    }

    [Theory(DisplayName = "[UC-031] [APIL-135 AC5] the descriptor's name and the provider's name are the name the "
        + "provider was given, on either carrier")]
    [InlineData(null)]
    [InlineData("X-Pat")]
    public void The_descriptor_is_named_as_the_provider(string? header)
    {
        var provider = Pat(new PatOptions { Name = "tokens", HeaderName = header });

        Assert.Equal("tokens", provider.Name);
        Assert.Equal("tokens", provider.Descriptor.Name);
    }

    [Fact(DisplayName = "[UC-030] [APIL-135 AC6] the bearer descriptor passes the OpenAPI writer and the independent "
        + "validator in a fixture")]
    public void The_bearer_descriptor_is_a_valid_declaration()
    {
        Assert.Equal("""{"pat":{"type":"http","scheme":"bearer","bearerFormat":"PAT"}}""", Declared(Pat()));
    }

    [Fact(DisplayName = "[UC-030] [APIL-135 AC6] the header descriptor passes the OpenAPI writer and the independent "
        + "validator in a fixture")]
    public void The_header_descriptor_is_a_valid_declaration()
    {
        var provider = Pat(new PatOptions { Name = "tokens", HeaderName = "X-Api-Token" });

        Assert.Equal("""{"tokens":{"type":"apiKey","name":"X-Api-Token","in":"header"}}""", Declared(provider));
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC5] a prefix and a length bound do not change the declared scheme")]
    public void Options_other_than_the_carrier_do_not_change_the_scheme()
    {
        var provider = Pat(new PatOptions { Prefix = "pat_", MaxTokenLength = 64 });

        Assert.Equal("""{"pat":{"type":"http","scheme":"bearer","bearerFormat":"PAT"}}""", Declared(provider));
    }
}
