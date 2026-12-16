using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapWalkDocsTests
{
    private static string Flat(string path) =>
        Regex.Replace(File.ReadAllText(LibraryTree.Path(path.Split('/'))), @"\s+", " ");

    [Theory(DisplayName = "[UC-030] [APIL-131 L4] the pages state the limits of the walk for a marker below the top "
                          + "level as the code has them, and what happens beyond them")]
    [InlineData("docs/dynamic-fields.md", "is not refused, and the OpenAPI document publishes it as a plain map")]
    [InlineData("docs/configuration-manual.md", "is not seen and is published as a plain map")]
    public void The_limits_are_stated(string page, string beyond)
    {
        var text = Flat(page);

        Assert.Contains($"{ConfiguredMapContainer.MaxDepth} levels of nested types", text);
        Assert.Contains($"{OpenApiBodySchema.MaxTypes} distinct types of one body", text);
        Assert.Contains(beyond, text);
    }
}
