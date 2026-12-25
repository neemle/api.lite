using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ChallengeDefaultTests
{
    private static AuthSchemeDescriptor Http(string scheme, ResourceMetadata? metadata = null) =>
        new("only", OpenApiSecuritySchemeObject.Http(scheme)) { ResourceMetadata = metadata };

    private static (string? Missing, string? Rejected, string? Broken) Rows(AuthSchemeDescriptor descriptor)
    {
        var provider = new AdvertisedProvider(descriptor, new FakeAuthenticationProvider("a"));
        var challenges = new ProviderChallenges([provider]);
        return (
            challenges.Missing()?.Render(),
            challenges.Rejected(provider)?.Render(),
            challenges.Broken(provider)?.Render());
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-140 AC2] scope lists the declared and the flow scopes, quoted, "
        + "space-separated, once each, without offline_access compared ordinally")]
    public void Scope_is_the_metadata_list()
    {
        var descriptor = MetadataProviders.OAuth2(
            MetadataProviders.Metadata(scopes: ["read", "offline_access", "write"]),
            "oauth2",
            MetadataProviders.Client("write", "admin", "offline_access", "Offline_Access"));

        var rows = Rows(descriptor);

        Assert.Equal("Bearer scope=\"read write Offline_Access admin\"", rows.Missing);
        Assert.Equal("Bearer error=\"invalid_token\", scope=\"read write Offline_Access admin\"", rows.Rejected);
        Assert.Equal("Bearer", rows.Broken);
    }

    [Fact(DisplayName = "[SEC][UC-032] [APIL-140 AC2] scope is omitted when offline_access was the only one")]
    public void An_empty_scope_is_omitted()
    {
        var descriptor = MetadataProviders.OAuth2(
            MetadataProviders.Metadata(scopes: ["offline_access"]),
            "oauth2",
            MetadataProviders.Client("offline_access"));

        Assert.Equal("Bearer", Rows(descriptor).Missing);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC2] an advertised descriptor has a default challenge: its http "
        + "scheme as written, bearer spelled Bearer, and Bearer for every other kind")]
    [InlineData("oauth2", "Bearer")]
    [InlineData("openid", "Bearer")]
    [InlineData("bearer", "Bearer")]
    [InlineData("basic", "Basic")]
    [InlineData("apikey", "Bearer")]
    public void Advertised_descriptors_have_a_default(string kind, string token)
    {
        var descriptor = kind switch
        {
            "oauth2" => MetadataProviders.OAuth2(),
            "openid" => MetadataProviders.OpenId(),
            "bearer" => MetadataProviders.Bearer(MetadataProviders.Metadata()),
            "basic" => Http("Basic", MetadataProviders.Metadata()),
            _ => MetadataProviders.ApiKey(MetadataProviders.Metadata()),
        };

        var rows = Rows(descriptor);

        Assert.Equal(token, rows.Missing);
        Assert.Equal(token + " error=\"invalid_token\"", rows.Rejected);
        Assert.Equal(token, rows.Broken);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC2] [APIL-140 AC5] a descriptor that is not advertised has no "
        + "default challenge in any row")]
    [InlineData("bearer")]
    [InlineData("basic")]
    [InlineData("apikey")]
    public void Unadvertised_descriptors_have_none(string kind)
    {
        var descriptor = kind switch
        {
            "apikey" => MetadataProviders.ApiKey(),
            "bearer" => MetadataProviders.Bearer(),
            _ => Http(kind),
        };

        var rows = Rows(descriptor);

        Assert.Equal((null, null, null), rows);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-140 AC5] a walk given no challenges answers the plain outcomes, even "
        + "for an advertised provider")]
    public async Task A_walk_without_challenges_is_plain()
    {
        var passes = AdvertisedProvider.Of("first", FakeAuthStep.Anonymous());
        var refuses = AdvertisedProvider.Of("second", FakeAuthStep.Failed());
        var bound = TimeSpan.FromMinutes(1);

        var anonymous = await ProviderWalk.RunAsync(new DefaultHttpContext(), [passes], bound, TimeProvider.System);
        var failed = await ProviderWalk.RunAsync(new DefaultHttpContext(), [refuses], bound, TimeProvider.System);

        Assert.Same(ChainOutcome.Anonymous, anonymous);
        Assert.Same(ChainOutcome.Failed, failed);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-140 AC2] the PAT provider, by header or bearer, has no default challenge")]
    public void The_pat_provider_has_none()
    {
        Func<string, CancellationToken, ValueTask<PatIdentity?>> lookup = (_, _) => default;
        IAuthenticationProvider[] providers =
        [
            new PatAuthenticationProvider(lookup),
            new PatAuthenticationProvider(lookup, new PatOptions { HeaderName = "X-Pat", Name = "patHeader" }),
        ];

        var challenges = new ProviderChallenges(providers);

        Assert.Null(challenges.Missing());
        Assert.All(providers, provider => Assert.Null(challenges.Rejected(provider)));
        Assert.All(providers, provider => Assert.Null(challenges.Broken(provider)));
    }
}
