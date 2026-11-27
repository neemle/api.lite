using System.Globalization;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class McpArgsBinderRuntimeTests
{
    private static string[] Clauses =>
        [McpEmptyString.Clear, McpEmptyString.OptionalId, McpEmptyString.RequiredId, McpEmptyString.SetBlank, McpEmptyString.FreeForm];

    [Fact(DisplayName = "shared points binding still accepts an established JSON numeric string")]
    public void Shared_points_binding_accepts_a_numeric_string()
    {
        using var document = JsonDocument.Parse("{\"points\":\"8\"}");

        Assert.True(McpArgs.TryClearableInteger(
            document.RootElement, "points", out var value, out var error), error);
        Assert.True(value.IsSet);
        Assert.Equal(8, value.Value);
    }


    [Theory(DisplayName = "strict integer binding keeps omitted, null, clear, zero and set distinct")]
    [InlineData("{}", ClearableState.Unchanged, null)]
    [InlineData("{\"value\":null}", ClearableState.Unchanged, null)]
    [InlineData("{\"value\":\"\"}", ClearableState.Cleared, null)]
    [InlineData("{\"value\":0}", ClearableState.Set, 0)]
    [InlineData("{\"value\":-17}", ClearableState.Set, -17)]
    public void Strict_integer_states(string json, ClearableState state, int? expected)
    {
        using var document = JsonDocument.Parse(json);

        Assert.True(McpArgs.TryStrictNumericInteger(
            document.RootElement, "value", out var value, out var error), error);
        Assert.Equal(state, value.State);
        Assert.Equal(expected, value.Value);
    }


    [Theory(DisplayName = "strict number binding keeps omitted, null, clear, zero and set distinct")]
    [InlineData("{}", ClearableState.Unchanged, null)]
    [InlineData("{\"value\":null}", ClearableState.Unchanged, null)]
    [InlineData("{\"value\":\"\"}", ClearableState.Cleared, null)]
    [InlineData("{\"value\":0}", ClearableState.Set, 0d)]
    [InlineData("{\"value\":-17.25}", ClearableState.Set, -17.25d)]
    public void Strict_number_states(string json, ClearableState state, double? expected)
    {
        using var document = JsonDocument.Parse(json);

        Assert.True(McpArgs.TryStrictNumericDouble(
            document.RootElement, "value", out var value, out var error), error);
        Assert.Equal(state, value.State);
        Assert.Equal(expected, value.Value);
    }


    [Theory(DisplayName = "strict numeric binding refuses strings and wrong JSON kinds before dispatch")]
    [InlineData("{\"value\":\"0\"}")]
    [InlineData("{\"value\":\"1.5\"}")]
    [InlineData("{\"value\":\" \"}")]
    [InlineData("{\"value\":true}")]
    [InlineData("{\"value\":[]}")]
    [InlineData("{\"value\":{}}")]
    public void Strict_numeric_refuses_non_numeric_tokens(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.False(McpArgs.TryStrictNumericInteger(
            document.RootElement, "value", out var integer, out var integerError));
        Assert.False(McpArgs.TryStrictNumericDouble(
            document.RootElement, "value", out var number, out var numberError));
        Assert.Equal(ClearableState.Unchanged, integer.State);
        Assert.Equal(ClearableState.Unchanged, number.State);
        Assert.Contains("Nothing was changed", integerError, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", numberError, StringComparison.Ordinal);
    }


    [Theory(DisplayName = "integer binding refuses fractional and out-of-range numeric tokens")]
    [InlineData("{\"value\":1.5}")]
    [InlineData("{\"value\":2147483648}")]
    public void Strict_integer_refuses_unrepresentable_numbers(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.False(McpArgs.TryStrictNumericInteger(
            document.RootElement, "value", out var value, out _));
        Assert.True(value.IsUnchanged);
    }


    [Fact]
    public void A_blank_string_argument_reads_as_absent_so_a_published_default_can_fire()
    {
        using var doc = JsonDocument.Parse("""{"label":"","other":"  "}""");
        var args = doc.RootElement;

        Assert.Equal("", McpArgs.Str(args, "label"));

        Assert.Null(McpArgs.StrNonBlank(args, "label"));
        Assert.Null(McpArgs.StrNonBlank(args, "other"));
        Assert.Null(McpArgs.StrNonBlank(args, "absent"));
    }


    [Fact]
    public void A_supplied_label_is_still_passed_through_unchanged()
    {
        using var doc = JsonDocument.Parse("""{"label":"DEV lane 7"}""");

        Assert.Equal("DEV lane 7", McpArgs.StrNonBlank(doc.RootElement, "label"));
    }


    [Fact(DisplayName = "Clearable<Guid>'s three states stay distinct: UNCHANGED, CLEAR and SET are three different requests")]
    public void The_three_clearable_states_never_collapse()
    {
        Assert.Null(McpArgs.ClearableRef(Clearable<Guid>.Unchanged));
        Assert.Equal("", McpArgs.ClearableRef(Clearable<Guid>.Cleared));

        var set = Guid.Parse("44444444-4444-4444-4444-444444444444");
        Assert.Equal(set.ToString(), McpArgs.ClearableRef(Clearable<Guid>.Of(set)));

        Assert.NotEqual(McpArgs.ClearableRef(Clearable<Guid>.Unchanged), McpArgs.ClearableRef(Clearable<Guid>.Cleared));
        Assert.NotEqual(McpArgs.ClearableRef(Clearable<Guid>.Cleared), McpArgs.ClearableRef(Clearable<Guid>.Of(set)));
    }


    [Theory(DisplayName = "the binder reads absent, \"\" and a UUID as the three distinct states, and refuses anything else")]
    [InlineData("{}", ClearableState.Unchanged)]
    [InlineData("""{"reviewerUserId":null}""", ClearableState.Unchanged)]
    [InlineData("""{"reviewerUserId":""}""", ClearableState.Cleared)]
    [InlineData("""{"reviewerUserId":"44444444-4444-4444-4444-444444444444"}""", ClearableState.Set)]
    public void The_binder_keeps_the_three_states_apart(string json, ClearableState expected)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.True(McpArgs.TryClearableGuid(doc.RootElement, "reviewerUserId", out var value, out _));
        Assert.Equal(expected, value.State);
    }


    [Fact(DisplayName = "the clearable integer binder reads \"\" as CLEAR, absence as UNCHANGED and a number as SET")]
    public void The_clearable_integer_binder_keeps_three_states()
    {
        using var cleared = JsonDocument.Parse("""{"points":""}""");
        Assert.True(McpArgs.TryClearableInteger(cleared.RootElement, "points", out var c, out _));
        Assert.Equal(ClearableState.Cleared, c.State);

        using var absent = JsonDocument.Parse("{}");
        Assert.True(McpArgs.TryClearableInteger(absent.RootElement, "points", out var u, out _));
        Assert.Equal(ClearableState.Unchanged, u.State);

        using var set = JsonDocument.Parse("""{"points":5}""");
        Assert.True(McpArgs.TryClearableInteger(set.RootElement, "points", out var s, out _));
        Assert.Equal(ClearableState.Set, s.State);
        Assert.Equal(5, s.Value);
    }

    [Fact(DisplayName = "the rule is the five clauses joined by single spaces, so a clause dropped from it is noticed")]
    public void The_rule_is_the_concatenation_of_its_clauses()
    {
        Assert.Equal(McpEmptyString.Rule, string.Join(" ", Clauses));
        foreach (var clause in Clauses) Assert.Contains(clause, McpEmptyString.Rule, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a clearable refused for a value that is neither a value nor an empty string states the clear rule")]
    public void A_refused_clearable_states_the_clear_clause()
    {
        Assert.False(McpArgs.TryStrictNumericInteger(Arguments("""{"points":"eight"}"""), "points", out _, out var error));

        Assert.Contains(McpEmptyString.Clear, error, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", error, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "an unreadable optional id states the optional-id clause beside the reason it was refused")]
    public void A_refused_optional_id_states_the_optional_id_clause()
    {
        Assert.False(McpArgs.TryGuid(Arguments("""{"batchId":"not-a-uuid"}"""), "batchId", out _, out var error));

        Assert.Contains(McpEmptyString.OptionalId, error, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "an empty or blank set is refused, naming the argument and telling the caller to omit it")]
    public void A_blank_set_is_refused_with_the_set_clause()
    {
        foreach (var blank in new[] { "", "   " })
        {
            Assert.False(McpArgs.TryStrSet(Arguments($$"""{"labels":"{{blank}}"}"""), "labels", out var value, out var error));
            Assert.Null(value);
            Assert.StartsWith("labels must not be blank", error, StringComparison.Ordinal);
            Assert.Contains(McpEmptyString.SetBlankTail, error, StringComparison.Ordinal);
        }
    }


    [Fact(DisplayName = "an empty string on an optional id, number or date that is not clearable binds to nothing, exactly as omitting it does")]
    public void An_empty_optional_non_clearable_value_is_the_same_as_omitted()
    {
        var empty = Arguments("""{"x":""}""");
        var omitted = Arguments("""{}""");

        Assert.Null(McpArgs.GidN(empty, "x"));
        Assert.Null(McpArgs.IntN(empty, "x"));
        Assert.Null(McpArgs.DblN(empty, "x"));
        Assert.True(McpArgs.TryGuid(empty, "x", out var guid, out _));
        Assert.Null(guid);
        Assert.True(McpArgs.TryDate(empty, "x", out var date, out _));
        Assert.Null(date);

        Assert.Equal(McpArgs.GidN(omitted, "x"), McpArgs.GidN(empty, "x"));
        Assert.Equal(McpArgs.IntN(omitted, "x"), McpArgs.IntN(empty, "x"));
        Assert.Equal(McpArgs.DblN(omitted, "x"), McpArgs.DblN(empty, "x"));
    }


    [Fact(DisplayName = "an empty and an omitted optional id reach the admission stage as the same text")]
    public void An_empty_and_an_omitted_optional_id_reach_the_admission_stage_identically()
    {
        Assert.True(McpArgs.TryGuid(Arguments("""{"scopeId":""}"""), "scopeId", out var empty, out _));
        Assert.True(McpArgs.TryGuid(Arguments("""{}"""), "scopeId", out var omitted, out _));

        var staged = (Guid? value) => Convert.ToString(value, CultureInfo.InvariantCulture);
        Assert.Equal(staged(omitted), staged(empty));
        Assert.Equal("", staged(empty));
    }


    private static JsonElement Arguments(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }


    [Fact(DisplayName = "free text sent as an empty string is read as an empty string, not as an absent value")]
    public void Free_text_keeps_an_empty_string()
    {
        Assert.Equal("", McpArgs.Str(Arguments("""{"note":""}"""), "note"));
        Assert.Null(McpArgs.Str(Arguments("""{}"""), "note"));
    }

}
