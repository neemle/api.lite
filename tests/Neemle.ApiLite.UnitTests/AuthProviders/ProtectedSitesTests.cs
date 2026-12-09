using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtectedSitesTests
{
    private static ProtectedSites Sites(params string[] neededBy) =>
        ProtectedSites.Of(neededBy.Select(n => new ApiLiteRequirement(typeof(IAuthenticator), n)));

    [Fact(DisplayName = "[UC-029] a list of named actions is counted by its names")]
    public void Named_actions()
    {
        Assert.Equal(new ProtectedSites(3, "A.a, B.b, C.c"), Sites("A.a, B.b, C.c"));
    }

    [Fact(DisplayName = "[UC-029] the 'and N more' tail adds N to the count and is written once at the end")]
    public void The_more_tail()
    {
        Assert.Equal(new ProtectedSites(8, "A.a, B.b, C.c, D.d and 4 more"), Sites("A.a, B.b and 2 more", "C.c, D.d and 2 more"));
    }

    [Theory(DisplayName = "[UC-029] text that only looks like the tail is read as one name")]
    [InlineData("A.a and B.b")]
    [InlineData("A.a and x more")]
    [InlineData("A.a and  more")]
    [InlineData(" and 2 more")]
    public void Lookalike_tails_are_names(string neededBy)
    {
        var sites = Sites(neededBy);

        Assert.Equal(neededBy.Split(", ").Length, sites.Count);
        Assert.Equal(neededBy, sites.List);
    }

    [Fact(DisplayName = "[UC-029] a requirement of another service is not read")]
    public void Other_services_are_skipped()
    {
        var sites = ProtectedSites.Of([new ApiLiteRequirement(typeof(IAuthorizer), "A.a"), new ApiLiteRequirement(typeof(IAuthenticator), "B.b")]);

        Assert.Equal(new ProtectedSites(1, "B.b"), sites);
    }
}
