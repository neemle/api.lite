// Reviewer-authored test, admitted unchanged. Provenance: item APIL-217, pass FULL, round 2.
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class OperationSecurityAttackTests
{
    [Fact]
    public void Changing_the_scheme_changes_security_without_losing_other_declarations()
    {
        var original = OperationFixture.Compile();
        var source = OperationFixture.Source.Replace(
            "Scheme = \"bearer\"", "Scheme = \"other\"", StringComparison.Ordinal);
        var edited = OperationFixture.Compile(source);
        var before = Assert.Single(OperationFixture.Read(original, "OrgsController")).Security;
        var after = Assert.Single(OperationFixture.Read(edited, "OrgsController")).Security;

        Assert.Equal("bearer", before.Schemes);
        Assert.Equal("other", after.Schemes);
        Assert.Equal("org.write", after.Permission);
        Assert.Equal(before.DenialAudits, after.DenialAudits);
        Assert.NotEqual(before, after);
    }
}
