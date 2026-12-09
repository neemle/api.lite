using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-128 FULL 1")]
public sealed class ProviderAlternativeSecurityTests
{
    [Fact(DisplayName = "[SEC][UC-029] a REST IAuthenticator requirement is not satisfied by a provider on MCP")]
    public void Rest_authenticator_cannot_be_replaced_by_an_mcp_provider()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.Use(new StubProvider("mcp"));
        var requirement = new ApiLiteRequirement(typeof(IAuthenticator), "Things.Read") { OrProviderOn = AuthSurface.Mcp };

        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", requirement)], [], options.Auth);

        Assert.Single(missing);
        Assert.Contains("IAuthenticator", missing[0], StringComparison.Ordinal);
    }
}
