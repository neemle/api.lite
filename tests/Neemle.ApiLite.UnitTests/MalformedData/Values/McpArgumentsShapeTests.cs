using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.McpDocuments;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpArgumentsShapeTests
{
    private static readonly McpToolIndex Index = new([new McpToolSpec("t.none", "none", [])]);

    [Theory(DisplayName = "[SEC][APIL-207 AC13] 'arguments' that is not an object is refused by the kind it is")]
    [InlineData("7", "a number")]
    [InlineData("\"x\"", "a string")]
    [InlineData("[]", "an array")]
    [InlineData("true", "a boolean")]
    [InlineData("false", "a boolean")]
    public void Arguments_that_are_no_object_are_refused(string value, string kind) =>
        Assert.Equal(
            $"Tool 't.none': 'arguments' must be a JSON object; got {kind}. Nothing was run.",
            Index.ValidateShape("t.none", Of(value).GetProperty("a")));

    [Theory(DisplayName = "[APIL-207 AC13] an object or JSON null as 'arguments' is accepted")]
    [InlineData("{}")]
    [InlineData("null")]
    public void Arguments_that_are_an_object_or_null_are_accepted(string value) =>
        Assert.Null(Index.ValidateShape("t.none", Of(value).GetProperty("a")));

    [Fact(DisplayName = "[APIL-207 AC13] absent 'arguments' are accepted")]
    public void Absent_arguments_are_accepted() => Assert.Null(Index.ValidateShape("t.none", default(JsonElement)));
}
