using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class McpArgumentShapeTests
{
    [Fact(DisplayName = "a call that names each argument once is untouched by the check")]
    public void A_well_formed_call_is_not_refused_by_this_check()
    {
        Assert.Null(McpArgumentValidation.ValidateNoDuplicates("thing.search", Names("""{"q":"x","limit":10}""")));
        Assert.Null(McpArgumentValidation.ValidateNoDuplicates("thing.search", Names("{}")));
        Assert.Null(McpArgumentValidation.ValidateNoDuplicates("thing.search", []));
    }


    [Theory(DisplayName = "each duplicated name is named once, whatever its JSON shape or position")]
    [InlineData("""{"status":["Done"],"status":null}""", "status")]
    [InlineData("""{"active":true,"status":["Done"],"status":null}""", "status")]
    [InlineData("""{"excludeClosed":true,"excludeClosed":false}""", "excludeClosed")]
    [InlineData("""{"reviewerUserId":"@me","reviewerUserId":null}""", "reviewerUserId")]
    [InlineData("""{"scopeId":"a","scopeId":"b"}""", "scopeId")]
    [InlineData("""{"q":"a","q":"b","q":"c"}""", "q")]
    public void A_duplicated_name_is_reported_once(string json, string named)
    {
        var refusal = McpArgumentValidation.ValidateNoDuplicates("thing.search", Names(json));

        Assert.NotNull(refusal);
        Assert.Contains(named, refusal!, StringComparison.Ordinal);
        Assert.Equal(1, Occurrences(refusal!, named + " appear") + Occurrences(refusal!, named + ","));
    }


    [Fact(DisplayName = "the refusal names the tool it refused, so one wording serves every tool")]
    public void The_refusal_names_its_tool()
    {
        Assert.Contains("Tool 'note.put'",
            McpArgumentValidation.ValidateNoDuplicates("note.put", Names("""{"key":"a","key":"b"}"""))!,
            StringComparison.Ordinal);
    }


    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }


    private static IEnumerable<string> Names(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return McpArgs.ArgumentNames(doc.RootElement).ToList();
    }


    [Fact]
    public void A_bare_string_is_accepted_as_a_one_element_set()
    {
        Assert.True(BindSet("""{"status":"Done"}""", "status", out var value, out _));
        Assert.Equal(["Done"], value);
    }


    private static bool BindSet(string json, string name, out List<string>? value, out string error)
    {
        using var doc = JsonDocument.Parse(json);
        return McpArgs.TryStrSet(doc.RootElement, name, out value, out error);
    }


    [Fact]
    public void A_missing_or_non_object_arguments_member_reads_as_no_arguments()
    {
        Assert.Empty(McpArgs.ArgumentNames(default));
        Assert.Empty(McpArgs.ArgumentNames(JsonDocument.Parse("null").RootElement));
        Assert.Empty(McpArgs.ArgumentNames(JsonDocument.Parse("\"a string\"").RootElement));
        Assert.Empty(McpArgs.ArgumentNames(JsonDocument.Parse("{}").RootElement));
    }


    [Fact]
    public void A_missing_or_non_object_arguments_member_yields_no_kinds()
    {
        Assert.Empty(McpArgs.ArgumentKinds(default));
        Assert.Empty(McpArgs.ArgumentKinds(JsonDocument.Parse("null").RootElement));
        Assert.Empty(McpArgs.ArgumentKinds(JsonDocument.Parse("\"a string\"").RootElement));
        Assert.Empty(McpArgs.ArgumentKinds(JsonDocument.Parse("{}").RootElement));
    }


}
