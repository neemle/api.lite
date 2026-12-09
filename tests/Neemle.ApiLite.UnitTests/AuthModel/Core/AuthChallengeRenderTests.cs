using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthChallengeRenderTests
{
    [Fact(DisplayName = "[UC-029] the RFC 9728 and RFC 6750 vector renders as the literal of the RFC text")]
    public void The_resource_metadata_and_scope_vector_renders_as_the_rfc_literal()
    {
        var challenge = new AuthChallenge("Bearer")
        {
            ResourceMetadata = "https://api.example/.well-known/oauth-protected-resource",
            Scope = "read write",
        };

        Assert.Equal(
            "Bearer resource_metadata=\"https://api.example/.well-known/oauth-protected-resource\", "
            + "scope=\"read write\"",
            challenge.Render());
    }

    [Fact(DisplayName = "[UC-029] the RFC 6750 invalid_token example renders as the literal of section 3")]
    public void The_rfc_6750_invalid_token_example_renders_as_the_literal()
    {
        var challenge = new AuthChallenge("Bearer")
        {
            Realm = "example",
            Error = "invalid_token",
            ErrorDescription = "The access token expired",
        };

        Assert.Equal(
            "Bearer realm=\"example\", error=\"invalid_token\", error_description=\"The access token expired\"",
            challenge.Render());
    }

    [Fact(DisplayName = "[UC-029] the RFC 9728 section 5.1 example renders with the metadata url alone")]
    public void The_rfc_9728_example_renders_with_the_metadata_url_alone()
    {
        var challenge = new AuthChallenge("Bearer")
        {
            ResourceMetadata = "https://resource.example.com/.well-known/oauth-protected-resource",
        };

        Assert.Equal(
            "Bearer resource_metadata=\"https://resource.example.com/.well-known/oauth-protected-resource\"",
            challenge.Render());
    }

    [Fact(DisplayName = "[UC-029] a challenge with no parameter renders the scheme token alone")]
    public void A_challenge_with_no_parameter_renders_the_scheme_alone()
    {
        Assert.Equal("Bearer", new AuthChallenge("Bearer").Render());
        Assert.Equal("Bearer", new AuthChallenge("Bearer").Scheme);
    }

    [Fact(DisplayName = "[UC-029] every parameter renders quoted, in the fixed order, comma separated")]
    public void Every_parameter_renders_quoted_in_the_fixed_order()
    {
        var challenge = new AuthChallenge("Bearer")
        {
            Scope = "a b",
            ResourceMetadata = "https://api.example/m",
            ErrorDescription = "d",
            Error = "insufficient_scope",
            Realm = "r",
        };

        Assert.Equal(
            "Bearer realm=\"r\", error=\"insufficient_scope\", error_description=\"d\", "
            + "resource_metadata=\"https://api.example/m\", scope=\"a b\"",
            challenge.Render());
    }

    [Theory(DisplayName = "[UC-029] each single parameter renders under its own name")]
    [InlineData("realm", "Bearer realm=\"v\"")]
    [InlineData("error", "Bearer error=\"v\"")]
    [InlineData("error_description", "Bearer error_description=\"v\"")]
    [InlineData("resource_metadata", "Bearer resource_metadata=\"v\"")]
    [InlineData("scope", "Bearer scope=\"v\"")]
    public void Each_single_parameter_renders_under_its_own_name(string name, string expected)
    {
        var challenge = name switch
        {
            "realm" => new AuthChallenge("Bearer") { Realm = "v" },
            "error" => new AuthChallenge("Bearer") { Error = "v" },
            "error_description" => new AuthChallenge("Bearer") { ErrorDescription = "v" },
            "resource_metadata" => new AuthChallenge("Bearer") { ResourceMetadata = "v" },
            _ => new AuthChallenge("Bearer") { Scope = "v" },
        };

        Assert.Equal(expected, challenge.Render());
    }

    [Fact(DisplayName = "[UC-029] a null parameter is an absent parameter")]
    public void A_null_parameter_is_an_absent_parameter()
    {
        var challenge = new AuthChallenge("Basic") { Realm = null, Error = null, Scope = "s", ErrorDescription = null };

        Assert.Equal("Basic scope=\"s\"", challenge.Render());
        Assert.Null(challenge.Realm);
        Assert.Null(challenge.Error);
        Assert.Null(challenge.ErrorDescription);
        Assert.Null(challenge.ResourceMetadata);
    }

    [Fact(DisplayName = "[UC-029] the properties return what was set")]
    public void The_properties_return_what_was_set()
    {
        var challenge = new AuthChallenge("Bearer")
        {
            Realm = "r",
            Error = "e",
            ErrorDescription = "d",
            Scope = "s",
            ResourceMetadata = "https://api.example/m",
        };

        Assert.Equal(["r", "e", "d", "s", "https://api.example/m"], new[]
        {
            challenge.Realm, challenge.Error, challenge.ErrorDescription, challenge.Scope, challenge.ResourceMetadata,
        });
    }

    [Fact(DisplayName = "[UC-029] an escaped quote and an escaped backslash are written as given")]
    public void An_escaped_quote_and_an_escaped_backslash_are_written_as_given()
    {
        var challenge = new AuthChallenge("Bearer") { Realm = "a\\\"b", ErrorDescription = "c\\\\d" };

        Assert.Equal("Bearer realm=\"a\\\"b\", error_description=\"c\\\\d\"", challenge.Render());
    }
}
