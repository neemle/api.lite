// APIL-215, FULL pass, round 1: a reviewer-supplied test, placed unchanged below this header.

using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RestGoldenSecurityAttackTests
{
    [Fact(DisplayName =
        "[SEC][UC-030] The REST golden distinguishes a restricted " +
        "scheme from unrestricted authentication")]
    public void Losing_the_scheme_restriction_changes_the_document()
    {
        using var document = JsonDocument.Parse(
            RestGoldenFixture.Output.OpenApi);

        var paths = document.RootElement.GetProperty("paths");

        string Security(string path) =>
            paths.GetProperty(path)
                .GetProperty("get")
                .GetProperty("security")
                .GetRawText();

        var restricted = Security("/api/golden/items/search");
        var unrestricted = Security("/api/golden/owned");

        Assert.Equal("""[{"bearer":[]}]""", restricted);

        Assert.NotEqual(unrestricted, restricted);
    }
}
