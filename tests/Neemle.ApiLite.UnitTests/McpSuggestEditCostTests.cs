using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (QA finding F2, mutant P7): a suggestion is a declared name within two edits of the supplied one. The
// pinned rows never made the COST of one kind of edit observable: the deletion step of McpArgumentValidation's
// distance counted 2 instead of 1 and every suggestion stayed the same. Each row below sits on the edge of the
// bound (two edits suggest, three do not) for one kind of edit, or for two kinds together, and no name is a prefix of
// the other, so the prefix tier does not answer first.
[Trait("Layer", "Unit")]
public sealed class McpSuggestEditCostTests
{
    [Theory(DisplayName = "an edit of each kind costs one, so two edits suggest the declared name and three do not")]
    [InlineData("ace", "abcde", "abcde")]
    [InlineData("ae", "abcde", null)]
    [InlineData("abcde", "ace", "ace")]
    [InlineData("abcde", "ae", null)]
    [InlineData("axcxe", "abcde", "abcde")]
    [InlineData("xxxde", "abcde", null)]
    [InlineData("axde", "abcde", "abcde")]
    [InlineData("xbcdez", "abcde", "abcde")]
    [InlineData("ABXDE", "abcde", "abcde")]
    public void An_edit_of_each_kind_costs_one(string supplied, string declared, string? expected)
    {
        Assert.Equal(expected, McpArgumentValidation.Suggest(supplied, [declared]));
    }
}
