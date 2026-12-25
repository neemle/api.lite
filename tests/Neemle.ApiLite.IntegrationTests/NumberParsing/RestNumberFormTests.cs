using Xunit;
using static Neemle.ApiLite.Tests.RestValueHost;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(RestValueHost))]
public sealed class RestNumberFormTests
{
    [Theory(DisplayName = "[SEC][APIL-152] a route number with a group separator answers 400 naming it, double, "
                          + "float and decimal, required and nullable, and the action does not run")]
    [InlineData("d/{v}", "1,5", "double")]
    [InlineData("d/{v}", "1,000", "double")]
    [InlineData("f/{v}", "1,5", "float")]
    [InlineData("m/{v}", "1,5", "decimal")]
    [InlineData("m/{v}", "1,000.5", "decimal")]
    [InlineData("nd/{v}", "1,5", "double")]
    [InlineData("nf/{v}", "1,000", "float")]
    [InlineData("nm/{v}", "1,5", "decimal")]
    public async Task A_route_number_with_a_group_separator_is_refused(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    [Theory(DisplayName = "[SEC][APIL-152] a required query number with a group separator, or sent twice, answers 400 "
                          + "and the action does not run")]
    [InlineData("qr", "?d=1,5&f=1", "d", "double")]
    [InlineData("qr", "?d=1,2&f=1", "d", "double")]
    [InlineData("qr", "?d=1&d=2&f=1", "d", "double")]
    [InlineData("qr", "?d=1&f=1,000", "f", "float")]
    [InlineData("qr", "?d=1&f=1&f=2", "f", "float")]
    [InlineData("qm", "?m=1,5", "m", "decimal")]
    [InlineData("qm", "?m=1&m=2", "m", "decimal")]
    public async Task A_required_query_number_with_a_group_separator_is_refused(
        string route, string query, string name, string type) =>
        Assert.Equal(
            Refusal($"query parameter '{name}' is required and must be a valid {type}"),
            await Get(route, query: query));

    [Theory(DisplayName = "[SEC][APIL-152] a nullable query number with a group separator, or sent twice, answers 400 "
                          + "and the action does not run")]
    [InlineData("?d=1,5", "d", "double")]
    [InlineData("?d=1,2", "d", "double")]
    [InlineData("?d=1,000", "d", "double")]
    [InlineData("?d=1&d=2", "d", "double")]
    [InlineData("?f=1,5", "f", "float")]
    [InlineData("?f=1&f=2", "f", "float")]
    [InlineData("?m=1,5", "m", "decimal")]
    [InlineData("?m=1&m=2", "m", "decimal")]
    public async Task A_nullable_query_number_with_a_group_separator_is_refused(
        string query, string name, string type) =>
        Assert.Equal(Refusal($"query parameter '{name}' must be a valid {type}"), await Get("q", query: query));

    [Theory(DisplayName = "[APIL-152] a number written with a point or an exponent is read as before")]
    [InlineData("d/{v}", "1.5", "1.5")]
    [InlineData("d/{v}", "1e3", "1000")]
    [InlineData("f/{v}", "-2.5", "-2.5")]
    [InlineData("nd/{v}", "1e3", "1000")]
    [InlineData("m/{v}", "1.50", "1.50")]
    [InlineData("nm/{v}", "1e3", "1000")]
    public async Task A_number_without_a_group_separator_is_read(string route, string value, string seen) =>
        Assert.Equal(new Answer(200, seen, true), await Get(route, value));
}
