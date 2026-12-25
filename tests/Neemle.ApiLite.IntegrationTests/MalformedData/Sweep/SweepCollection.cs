using Xunit;

namespace Neemle.ApiLite.Tests;

[CollectionDefinition(nameof(SweepHost))]
public sealed class SweepCollection : ICollectionFixture<SweepHost>;
