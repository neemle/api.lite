using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class McpArgumentNameValidationTests
{
    private static readonly string[] SearchArgs = ["scopeId", "q", "limit", "offset"];


    [Fact]
    public void Every_declared_argument_is_accepted()
    {
        Assert.Null(McpArgumentValidation.Validate("thing.search", SearchArgs, SearchArgs));
    }

    [Fact]
    public void A_subset_of_the_declared_arguments_is_accepted()
    {
        Assert.Null(McpArgumentValidation.Validate("thing.search", SearchArgs, ["scopeId", "q"]));
    }

    [Fact]
    public void Supplying_no_arguments_is_accepted()
    {
        Assert.Null(McpArgumentValidation.Validate("thing.search", SearchArgs, []));
    }

    [Fact]
    public void A_declared_legacy_alias_needs_no_special_case()
    {
        string[] update = ["id", "summary", "description"];
        Assert.Null(McpArgumentValidation.Validate("thing.update", update, ["id", "description"]));
    }


    [Fact]
    public void A_misspelt_argument_is_rejected_and_suggests_the_declared_name()
    {
        var error = McpArgumentValidation.Validate("thing.search", SearchArgs, ["scopeId", "query"]);

        Assert.NotNull(error);
        Assert.Contains("'query'", error);
        Assert.Contains("did you mean 'q'?", error);
        Assert.Contains("thing.search", error);
        Assert.Contains("scopeId", error);
        Assert.Contains("offset", error);
    }

    [Fact]
    public void An_undeclared_argument_is_rejected_without_a_bogus_suggestion()
    {
        string[] create = ["scopeId", "title", "type", "priority", "summary", "description", "status"];

        var error = McpArgumentValidation.Validate("thing.create", create, ["scopeId", "parentId"]);

        Assert.NotNull(error);
        Assert.Contains("'parentId'", error);
        Assert.DoesNotContain("did you mean", error);
    }

    [Fact]
    public void A_case_mismatch_is_rejected_and_suggests_the_declared_casing()
    {
        var error = McpArgumentValidation.Validate("thing.search", SearchArgs, ["ScopeId"]);

        Assert.NotNull(error);
        Assert.Contains("did you mean 'scopeId'?", error);
    }

    [Fact]
    public void All_unknown_arguments_are_reported_together()
    {
        var error = McpArgumentValidation.Validate("thing.search", SearchArgs, ["query", "lmit"]);

        Assert.NotNull(error);
        Assert.Contains("'query'", error);
        Assert.Contains("'lmit'", error);
        Assert.Contains("arguments", error);
    }


    [Theory]
    [InlineData("query", "q")]
    [InlineData("Query", "q")]
    [InlineData("sco", "scopeId")]
    public void A_prefix_relationship_is_enough_to_suggest(string supplied, string expected)
    {
        Assert.Equal(expected, McpArgumentValidation.Suggest(supplied, SearchArgs));
    }

    [Theory]
    [InlineData("ofset", "offset")]
    [InlineData("limt", "limit")]
    [InlineData("scopeld", "scopeId")]
    public void An_ordinary_typo_is_suggested_by_edit_distance(string supplied, string expected)
    {
        Assert.Equal(expected, McpArgumentValidation.Suggest(supplied, SearchArgs));
    }

    [Theory]
    [InlineData("parentId")]
    [InlineData("mentions")]
    [InlineData("completelyUnrelated")]
    public void An_unrelated_name_gets_no_suggestion(string supplied)
    {
        Assert.Null(McpArgumentValidation.Suggest(supplied, SearchArgs));
    }

    [Fact]
    public void The_suggestion_is_deterministic_when_candidates_tie()
    {
        string[] declared = ["alpha", "alphb"];

        var first = McpArgumentValidation.Suggest("alph", declared);
        for (var i = 0; i < 20; i++)
            Assert.Equal(first, McpArgumentValidation.Suggest("alph", declared));

        Assert.Equal("alpha", first);
    }

    [Fact]
    public void A_tool_that_declares_nothing_still_rejects_arguments()
    {
        var error = McpArgumentValidation.Validate("some.tool", [], ["anything"]);

        Assert.NotNull(error);
        Assert.Contains("'anything'", error);
        Assert.Contains("(none)", error);
    }
}
