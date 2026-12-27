using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Review", "APIL-160 FULL 3")]
public sealed class UseCaseInventoryCompilationTests
{
#if NET10_0
    private const string DisplayName =
        "Inventory compilation regression: .NET 10";
#else
    private const string DisplayName =
        "Inventory compilation regression: other target";
#endif

    [Fact(DisplayName = DisplayName)]
    public void Inventory_respects_project_compilation_symbols()
    {
        var names = UseCaseInventory.DisplayNames(
            "tests/Neemle.ApiLite.UnitTests");

        Assert.Contains(DisplayName, names);
    }
}
