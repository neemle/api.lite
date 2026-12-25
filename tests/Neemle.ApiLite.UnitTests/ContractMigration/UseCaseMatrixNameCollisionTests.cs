using Xunit;

namespace Neemle.ApiLite.Tests.ContractMigration;

[Trait("Review", "APIL-160 FULL 2")]
public sealed class UseCaseMatrixNameCollisionTests
{
    public const string OutsideDisplayName =
        "[SEC][UC-029] APIL-160 source-folder boundary fixture";

    [Fact(DisplayName = OutsideDisplayName)]
    public void Fixture_belongs_to_contract_migration()
    {
        Assert.Equal(
            "Neemle.ApiLite.Tests.ContractMigration",
            typeof(UseCaseMatrixNameCollisionTests).Namespace);
    }
}
