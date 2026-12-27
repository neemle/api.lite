using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
[Trait("Review", "APIL-147 FULL 1")]
public sealed class SchemeSubstitutionPerformanceTests
{
    [Fact]
    public void Unrestricted_operations_reuse_provider_alternatives()
    {
        const int operationCount = 128;

        var providers = new CountingProviderList(
            [
                Bearer("a"),
                Bearer("b"),
                Bearer("c"),
            ]);

        var paths = string.Join(
            ",",
            Enumerable.Range(0, operationCount)
                .Select(i => Operation($"/route{i}", Marker)));

        var expected = string.Join(
            ",",
            Enumerable.Range(0, operationCount)
                .Select(i => Operation(
                    $"/route{i}",
                    """[{"a":[]},{"b":[]},{"c":[]}]""")));

        var written = SecuritySubstitution.Apply(paths, providers);

        Assert.Equal(expected, written);
        Assert.Equal(1, providers.EnumerationCount);
    }

    private sealed class CountingProviderList
        : IReadOnlyList<IAuthenticationProvider>
    {
        private readonly IAuthenticationProvider[] _items;

        public CountingProviderList(
            IAuthenticationProvider[] items)
        {
            _items = items;
        }

        public int EnumerationCount { get; private set; }

        public int Count => _items.Length;

        public IAuthenticationProvider this[int index]
            => _items[index];

        public IEnumerator<IAuthenticationProvider> GetEnumerator()
        {
            EnumerationCount++;

            return ((IEnumerable<IAuthenticationProvider>)_items)
                .GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
            => GetEnumerator();
    }
}
