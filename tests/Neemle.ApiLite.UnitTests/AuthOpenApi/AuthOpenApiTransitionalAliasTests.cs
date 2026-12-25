using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiTransitionalAliasTests
{
    [Fact(DisplayName = "[UC-030] [APIL-131 AC5] [APIL-133 AC5] [APIL-160 AC3] the deleted transitional alias is "
                        + "not rewritten")]
    public void The_alias_is_not_rewritten()
    {
        static string Fragment(string security) => string.Join(
            ",", Operation("/a", security), Operation("/b", security, "post"), Operation("/c", security, "delete"));

        var marked = "," + Operation("/d", Marker);

        var result = SecuritySubstitution.Apply(Fragment(Alias) + marked, [Bearer("a"), Bearer("b"), Bearer("c")]);

        Assert.Equal(Fragment(Alias) + "," + Operation("/d", """[{"a":[]},{"b":[]},{"c":[]}]"""), result);
    }
}
