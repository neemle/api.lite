using Xunit;
using static Neemle.ApiLite.Tests.RestValueHost;

namespace Neemle.ApiLite.Tests;

// 803 provenance: APIL-207, pass FULL, round 2.
[Collection(nameof(RestValueHost))]
public sealed class RestRepeatedEmptyNumberTests
{
    [Theory]
    [InlineData("?d=1&d=", "d", "double")]
    [InlineData("?d=&d=1", "d", "double")]
    [InlineData("?f=1&f=", "f", "float")]
    [InlineData("?m=1&m=", "m", "decimal")]
    public Task Repeated_nullable_number_with_empty_occurrence_is_refused(
        string query, string name, string type) =>
        RefusesQuery(query, name, type);

    [Theory]
    [InlineData("qr", "?d=1&d=&f=1", "d", "double")]
    [InlineData("qr", "?d=1&f=&f=1", "f", "float")]
    [InlineData("qm", "?m=1&m=", "m", "decimal")]
    public Task Repeated_required_number_with_empty_occurrence_is_refused(
        string route, string query, string name, string type) =>
        RefusesRequiredQuery(route, query, name, type);
}
