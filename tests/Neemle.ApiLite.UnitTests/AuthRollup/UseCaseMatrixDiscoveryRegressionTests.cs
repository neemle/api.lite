using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests
{
    [Trait("Review", "APIL-160 FULL 1")]
    public sealed class UseCaseMatrixDiscoveryRegressionTests
    {
        private const string DisplayName =
            "[SEC][UC-029] block-scoped namespace discovery regression";

        [Fact(DisplayName = DisplayName)]
        public void DiscoversConventionallyIndentedTestClasses()
        {
            var scanner = typeof(UseCaseMatrixTests).GetMethod(
                "SecurityNames",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(scanner);

            var names = Assert.IsType<string[]>(
                scanner!.Invoke(null, null));

            Assert.Contains(DisplayName, names);
        }
    }
}
