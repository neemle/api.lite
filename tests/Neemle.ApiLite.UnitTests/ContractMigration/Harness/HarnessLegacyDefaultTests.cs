using Xunit;

namespace Neemle.ApiLite.Tests;

// TRANSITIONAL: APIL-199 deletes this file with the Legacy form it pins.
//
// APIL-192 added the declared form to the MCP security helpers without touching the Legacy default: the files that have
// not migrated yet keep compiling against, and behaving as, the Legacy fixture. These rows hold the Legacy text and the
// text the generators write from it by SHA-256 literals captured on the tree before the addition; any edit of the
// Legacy source (or a default flipped to the declared form) turns one of them red.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class HarnessLegacyDefaultTests
{
    [Fact(DisplayName = "the Legacy Head and Standard fixture sources are the text they were before APIL-192")]
    public void The_legacy_sources_are_unchanged()
    {
        Assert.Equal("0cd60e42e064e726788aca146a9d465a815c3f421c340a3f959f920a894fbf4a",
            DemoBuild.Hash(McpSecurityHarness.Head));
        Assert.Equal("06ad287f980db4282c748fd1b3f4463840ca33df1d58ffba4ec62972bab5a200",
            DemoBuild.Hash(McpSecurityHarness.Standard));
    }

    [Fact(DisplayName = "the default source of McpToolFixture is the text it was before APIL-192")]
    public void The_default_tool_source_is_unchanged()
    {
        Assert.Equal("d23b19608a783555665997a4722f080746e98075a4c827b1210d04bc04ffc82e",
            DemoBuild.Hash(McpToolFixture.Source(McpToolFixture.Named())));
    }

    [Fact(DisplayName = "the shared Legacy fixture generates the wrapper and the registration it generated before "
        + "APIL-192")]
    public void The_legacy_fixture_generates_what_it_did()
    {
        var fixture = McpSecurityHarness.Fixture;

        Assert.Equal("46ff90753c916f576434660ca87794d10b2bbb1c106623cb06c923dc5a1c6d8c",
            DemoBuild.Hash(fixture.Tools));
        // The registration names the fixture's assembly, which is unique per compilation: the name is read out first.
        Assert.Equal("88982c048ab355b7fe078928181d34ed9fd49cca154c62a9e1176eb5215ac397",
            DemoBuild.Hash(fixture.RegistrationText.Replace(fixture.Registration.Assembly, "ASM", StringComparison.Ordinal)));
    }
}
