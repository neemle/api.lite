using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests.AuthRollup;

[Trait("Review", "APIL-160 FULL 2")]
public sealed class UseCaseMatrixNameCollisionTests
{
    [Fact]
    public void Does_not_include_tests_outside_covered_folders()
    {
        var scanner = typeof(UseCaseMatrixTests).GetMethod(
            "SecurityNames",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(scanner);

        var names = Assert.IsType<string[]>(
            scanner!.Invoke(null, null));

        Assert.DoesNotContain(
            ContractMigration.UseCaseMatrixNameCollisionTests
                .OutsideDisplayName,
            names);
    }
}
