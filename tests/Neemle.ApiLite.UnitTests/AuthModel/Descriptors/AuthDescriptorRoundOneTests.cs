using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthDescriptorRoundOneTests
{
    [Theory(DisplayName = "[UC-030] resource metadata rejects invalid issuers")]
    [InlineData("http://as.example")]
    [InlineData("https://as.example/ten" + "ant?region=eu")]
    public void Resource_metadata_rejects_invalid_issuers(string issuer) =>
        Assert.Throws<ArgumentException>(() => new ResourceMetadata { AuthorizationServers = [issuer] });
}
