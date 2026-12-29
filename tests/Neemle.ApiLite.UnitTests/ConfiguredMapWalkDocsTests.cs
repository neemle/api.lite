using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapWalkDocsTests
{
    private static string Flat(string path) =>
        GeneratorCompileHarness.Flat(File.ReadAllText(LibraryTree.Path(path.Split('/'))));

    [Theory(DisplayName = "[UC-030] [APIL-131 L4] the pages state the limits of the walk for a marker below the top "
                          + "level as the code has them, and what is true of a container the walk does not see")]
    [InlineData("docs/dynamic-fields.md")]
    [InlineData("docs/configuration-manual.md")]
    public void The_limits_are_stated(string page)
    {
        var text = Flat(page);

        Assert.Contains($"{OpenApiBodySchema.MaxDepth} levels and {OpenApiBodySchema.MaxTypes} distinct types", text);
        Assert.DoesNotContain("plain map", text);
        Assert.DoesNotContain("32 levels", text);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 L4] a container the walk does not see is declared by the document like a "
                        + "top-level one and its values are not checked, and that is what the page says")]
    public void What_is_true_of_an_unseen_container_is_stated()
    {
        var text = Flat("docs/dynamic-fields.md");

        Assert.Contains("is not seen, so it is not refused", text);
        Assert.Contains("declares it like a top-level one, with its injection point", text);
        Assert.Contains("a request is not checked for its values", text);
    }
}
