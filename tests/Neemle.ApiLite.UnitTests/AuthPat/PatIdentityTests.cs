using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatIdentityTests
{
    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] an identity keeps its subject and token id, with no scope and no "
        + "expiry unless given")]
    public void An_identity_keeps_what_it_is_given()
    {
        var identity = new PatIdentity("someone", "tid-1");

        Assert.Equal("someone", identity.Subject);
        Assert.Equal("tid-1", identity.TokenId);
        Assert.Empty(identity.Scopes);
        Assert.Null(identity.ExpiresAt);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC9] an identity needs a non-blank subject: null, empty and "
        + "whitespace are refused at construction")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void A_blank_subject_is_refused(string? subject) =>
        Assert.ThrowsAny<ArgumentException>(() => new PatIdentity(subject!, "tid-1"));

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC9] an identity needs a non-blank token id: null, empty and "
        + "whitespace are refused at construction")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void A_blank_token_id_is_refused(string? tokenId) =>
        Assert.ThrowsAny<ArgumentException>(() => new PatIdentity("someone", tokenId!));
}
