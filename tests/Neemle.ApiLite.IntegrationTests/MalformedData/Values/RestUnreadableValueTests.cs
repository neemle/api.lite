using Xunit;
using static Neemle.ApiLite.Tests.RestValueHost;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(RestValueHost))]
public sealed class RestUnreadableValueTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    [Theory(DisplayName = "[SEC][APIL-207 AC12] a route double or float that is not finite answers 400 naming it, "
                          + "required or nullable, and the action does not run")]
    [InlineData("d/{v}", "NaN", "double")]
    [InlineData("d/{v}", "Infinity", "double")]
    [InlineData("d/{v}", "-Infinity", "double")]
    [InlineData("d/{v}", "1e999", "double")]
    [InlineData("f/{v}", "NaN", "float")]
    [InlineData("f/{v}", "Infinity", "float")]
    [InlineData("f/{v}", "-Infinity", "float")]
    [InlineData("f/{v}", "1e999", "float")]
    [InlineData("f/{v}", "1e39", "float")]
    [InlineData("nd/{v}", "NaN", "double")]
    [InlineData("nd/{v}", "Infinity", "double")]
    [InlineData("nd/{v}", "-Infinity", "double")]
    [InlineData("nd/{v}", "1e999", "double")]
    [InlineData("nf/{v}", "NaN", "float")]
    [InlineData("nf/{v}", "1e999", "float")]
    public async Task A_route_number_that_is_not_finite_is_refused(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    [Theory(DisplayName = "[SEC][APIL-207 AC12] a required query double or float that is not finite answers 400")]
    [InlineData("?d=NaN&f=1", "d", "double")]
    [InlineData("?d=Infinity&f=1", "d", "double")]
    [InlineData("?d=-Infinity&f=1", "d", "double")]
    [InlineData("?d=1e999&f=1", "d", "double")]
    [InlineData("?d=1&f=NaN", "f", "float")]
    [InlineData("?d=1&f=1e39", "f", "float")]
    public async Task A_required_query_number_that_is_not_finite_is_refused(string query, string name, string type) =>
        Assert.Equal(
            Refusal($"query parameter '{name}' is required and must be a valid {type}"),
            await Get("qr", query: query));

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a non-empty route value that does not parse for a nullable typed "
                          + "parameter answers 400 naming it, and the action does not run")]
    [InlineData("ni/{v}", "x", "int")]
    [InlineData("ni/{v}", "3000000000", "int")]
    [InlineData("nl/{v}", "x", "long")]
    [InlineData("nb/{v}", "yes", "bool")]
    [InlineData("nm/{v}", "x", "decimal")]
    [InlineData("nd/{v}", "x", "double")]
    [InlineData("nf/{v}", "x", "float")]
    [InlineData("nt/{v}", "x", "datetime")]
    [InlineData("no/{v}", "x", "dateonly")]
    [InlineData("ng/{v}", "abc", "guid")]
    public async Task An_unreadable_nullable_route_value_is_refused(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    [Theory(DisplayName = "[APIL-207 AC13] an empty or absent route value of a nullable typed parameter stays null")]
    [InlineData("ni/{v}")]
    [InlineData("nl/{v}")]
    [InlineData("nb/{v}")]
    [InlineData("nm/{v}")]
    [InlineData("nd/{v}")]
    [InlineData("nf/{v}")]
    [InlineData("nt/{v}")]
    [InlineData("no/{v}")]
    [InlineData("ng/{v}")]
    public async Task An_empty_nullable_route_value_stays_null(string route)
    {
        Assert.Equal(new Answer(200, "-", true), await Get(route, ""));
        Assert.Equal(new Answer(200, "-", true), await Get(route));
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC12][APIL-207 AC13] a non-empty query value that does not parse, or is not "
                          + "finite, for a nullable typed parameter answers 400 naming it")]
    [InlineData("?d=x", "d", "double")]
    [InlineData("?d=NaN", "d", "double")]
    [InlineData("?d=Infinity", "d", "double")]
    [InlineData("?d=-Infinity", "d", "double")]
    [InlineData("?d=1e999", "d", "double")]
    [InlineData("?f=x", "f", "float")]
    [InlineData("?f=NaN", "f", "float")]
    [InlineData("?f=1e39", "f", "float")]
    [InlineData("?i=x", "i", "int")]
    [InlineData("?i=1&i=2", "i", "int")]
    [InlineData("?i=%20", "i", "int")]
    [InlineData("?l=x", "l", "long")]
    [InlineData("?b=yes", "b", "bool")]
    [InlineData("?m=x", "m", "decimal")]
    [InlineData("?t=x", "t", "datetime")]
    [InlineData("?o=x", "o", "dateonly")]
    [InlineData("?g=abc", "g", "guid")]
    public async Task An_unreadable_nullable_query_value_is_refused(string query, string name, string type) =>
        Assert.Equal(Refusal($"query parameter '{name}' must be a valid {type}"), await Get("q", query: query));

    [Theory(DisplayName = "[APIL-207 AC13] an absent or empty query value of a nullable typed parameter stays null, "
                          + "and a nullable string takes any text")]
    [InlineData("", "-|-|-|-|-|-|-|-|-|-")]
    [InlineData("?d=&f=&i=&l=&b=&m=&t=&o=&g=&s=", "-|-|-|-|-|-|-|-|-|")]
    [InlineData("?s=NaN", "-|-|-|-|-|-|-|-|-|NaN")]
    public async Task An_empty_query_value_stays_null(string query, string seen) =>
        Assert.Equal(new Answer(200, seen, true), await Get("q", query: query));

    [Fact(DisplayName = "[APIL-207 AC13] readable nullable values reach the action")]
    public async Task Readable_values_reach_the_action() =>
        Assert.Equal(
            new Answer(200, $"1.5|2.5|3|4|True|5.5|2026|2025|{Id}|x", true),
            await Get("q", query: "?d=1.5&f=2.5&i=3&l=4&b=true&m=5.5&t=2026-01-02&o=2025-01-02&g=" + Id + "&s=x"));
}
