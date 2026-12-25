using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class UseCaseNamingTests
{
    private const string Project = "tests/Neemle.ApiLite.IntegrationTests";

    private static readonly Regex Prefixed = new(@"\A\[SEC\]\[UC-0\d\d\]", RegexOptions.None, TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[APIL-160 AC1] every security-tagged live test of APIL-73 starts with its use case")]
    public void Every_security_test_names_its_use_case()
    {
        var names = UseCaseInventory.DisplayNames(Project)
            .Where(name => name.Contains("[SEC]", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(names);
        Assert.Equal(Array.Empty<string>(), names.Where(name => !Prefixed.IsMatch(name)).ToArray());
    }
}
