using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class SchemeStartupTests
{
    private static ApiLiteRequirement Restricted(string schemes) =>
        new(typeof(IAuthenticator), "C.Act") { Schemes = schemes };

    private static IReadOnlyList<string> Refusals(Action<ApiLiteAuthOptions> configure, string? rest, string? mcp)
    {
        var auth = new ApiLiteAuthOptions();
        configure(auth);
        return AuthStartup.Refusals(
            auth,
            rest is null ? [] : [Module("A", Restricted(rest))],
            mcp is null ? [] : [Host("H", Restricted(mcp))]);
    }

    private static void Both(ApiLiteAuthOptions auth) => auth.Use(new StubProvider("a")).Use(new StubProvider("b"));

    private static void Split(ApiLiteAuthOptions auth)
    {
        auth.Rest.Use(new StubProvider("r"));
        auth.Mcp.Use(new StubProvider("m"));
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC5] an element that is no provider name is refused at start-up, "
        + "naming the action, the surface and the element")]
    [InlineData("a, b", " b")]
    [InlineData("a,,b", "")]
    [InlineData("", "")]
    [InlineData("a,", "")]
    [InlineData(" a", " a")]
    public void A_loose_list_is_refused(string list, string element)
    {
        var refusal = Assert.Single(Refusals(Both, list, null));

        Assert.StartsWith($"Auth.Rest: C.Act declares [Authorize(Scheme = \"{list}\")]", refusal);
        Assert.Contains($"the element '{element}' is not a provider name", refusal);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC4] [AC5] a name no surface registers is refused, and so is a "
        + "list with no provider of the action's surface")]
    [InlineData("A")]
    [InlineData("nope")]
    public void An_unknown_name_is_refused(string name)
    {
        var refusals = Refusals(Both, null, name);

        Assert.Equal(2, refusals.Count);
        Assert.Contains($"'{name}' is a provider of neither Auth.Rest nor Auth.Mcp.", refusals[0]);
        Assert.Contains("none of these names is a provider of Auth.Mcp.", refusals[1]);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC4] a single-surface action naming only the other surface's "
        + "provider is refused; an action on both surfaces naming one of each is accepted")]
    public void A_surface_needs_one_of_the_listed()
    {
        var refusal = Assert.Single(Refusals(Split, "m", null));

        Assert.Contains("none of these names is a provider of Auth.Rest.", refusal);
        Assert.Empty(Refusals(Split, "r,m", "r,m"));
        Assert.Empty(Refusals(Both, "a,b", "a,b"));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC4] a host with no Auth configuration accepts \"bearer\" only")]
    public void A_legacy_host_has_bearer()
    {
        Assert.Empty(Refusals(_ => { }, "bearer", "bearer"));
        Assert.Equal(2, Refusals(_ => { }, "key", null).Count);
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] the requirement of a restriction adds no protected site and no "
        + "second missing-service entry")]
    public void A_restriction_is_counted_once()
    {
        ApiLiteRequirement[] needs =
            [Protected("C.Act"), Restricted("bearer")];

        var missing = Assert.Single(ApiLiteExtensions.Missing(new Registered(), [Module("A", needs)]));

        Assert.Equal(1, ProtectedSites.Of(needs).Count);
        Assert.Equal(missing.IndexOf("C.Act", StringComparison.Ordinal), missing.LastIndexOf("C.Act", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC4] MapApiLite refuses a generated action whose listed provider "
        + "the surface lacks")]
    public async Task The_generated_restrictions_are_checked_at_start_up()
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => SchemeFixture.StartAsync(o =>
        {
            o.Auth.Rest.Use(new HeaderProvider("jwt"));
            o.Auth.Mcp.Use(new HeaderProvider("jwt")).Use(new HeaderProvider("key"));
        }));

        Assert.Contains(
            "Auth.Rest: Sec.SchemeController.Key (GET /api/v1/sch/key) declares [Authorize(Scheme = \"key\")]",
            refused.Message);
        Assert.DoesNotContain("Auth.Mcp:", refused.Message);
    }
}
