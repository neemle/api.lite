using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): where a route parameter's name ends, one character at a time, and that a parameter
// with no name names nothing.
[Trait("Layer", "Unit")]
public sealed class RouteTokenReaderBranchTests
{
    [Theory(DisplayName = "a parameter's name ends at a colon, an equals sign, a question mark, an inner brace or its own "
                          + "closing brace")]
    [InlineData("{a:guid}", "a")]
    [InlineData("{a=value}", "a")]
    [InlineData("{a?}", "a")]
    [InlineData("{a{b} }", "a")]
    [InlineData("{a}", "a")]
    [InlineData("{a-b.c}", "a-b.c")]
    public void A_name_ends_at_its_stop(string route, string expected) =>
        Assert.Equal([expected], RouteTokenReader.Names(route));

    [Theory(DisplayName = "asterisks open the name and a leading colon or equals sign belongs to it")]
    [InlineData("{*a}", "a")]
    [InlineData("{**a}", "a")]
    [InlineData("{:a}", ":a")]
    [InlineData("{=a}", "=a")]
    [InlineData("{*:a}", ":a")]
    public void A_name_starts_after_its_asterisks(string route, string expected) =>
        Assert.Equal([expected], RouteTokenReader.Names(route));

    [Theory(DisplayName = "a parameter that has no name, a literal brace and a brace that never closes name nothing")]
    [InlineData("{}")]
    [InlineData("{?}")]
    [InlineData("{**}")]
    [InlineData("{{a}}")]
    [InlineData("{a")]
    [InlineData("{a}}")]
    [InlineData("{a{b}}")]
    [InlineData("")]
    public void No_name(string route) => Assert.Empty(RouteTokenReader.Names(route));

    [Fact(DisplayName = "every parameter of a template is named, in order, around literal text")]
    public void Every_parameter_is_named() =>
        Assert.Equal(["x", "y"], RouteTokenReader.Names("a/{x}/b-{y?}/c/{{d}}"));
}
