using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpReadableTests
{
    private static JsonElement Of(string value) => JsonDocument.Parse("{\"a\":" + value + "}").RootElement;

    [Theory(DisplayName = "[APIL-207 AC13] TryReadable takes a readable value, and one that was not sent")]
    [InlineData("uuid", "null")]
    [InlineData("uuid", "\"\"")]
    [InlineData("uuid", "\"aaaaaaaa-0000-0000-0000-000000000001\"")]
    [InlineData("integer", "\"\"")]
    [InlineData("integer", "7")]
    [InlineData("integer", "\"7\"")]
    [InlineData("number", "\"\"")]
    [InlineData("number", "1.5")]
    [InlineData("number", "\"1.5\"")]
    [InlineData("boolean", "\"\"")]
    [InlineData("boolean", "true")]
    [InlineData("boolean", "false")]
    [InlineData("string", "\"\"")]
    [InlineData("string", "\"x\"")]
    [InlineData("string", "null")]
    public void A_readable_value_is_taken(string form, string value)
    {
        Assert.True(McpArgs.TryReadable(Of(value), "a", form, out var error));
        Assert.Equal("", error);
    }

    [Fact(DisplayName = "[APIL-207 AC13] TryReadable takes an absent argument and a document that is no object")]
    public void An_absent_argument_is_not_sent()
    {
        Assert.True(McpArgs.TryReadable(Of("1"), "b", "uuid", out _));
        Assert.True(McpArgs.TryReadable(JsonDocument.Parse("7").RootElement, "a", "integer", out _));
    }

    [Theory(DisplayName = "[APIL-207 AC13] TryReadable refuses a value of the wrong kind or unreadable for its form, "
                          + "naming the argument, the form and what it got")]
    [InlineData("uuid", "\"junk\"", "a must be a UUID; got \"junk\".")]
    [InlineData("uuid", "7", "a must be a UUID; got a number.")]
    [InlineData("integer", "1.5", "a must be a whole number; got 1.5.")]
    [InlineData("integer", "3000000000", "a must be a whole number; got 3000000000.")]
    [InlineData("integer", "true", "a must be a whole number; got a boolean.")]
    [InlineData("number", "1e999", "a must be a finite number; got 1e999.")]
    [InlineData("number", "\"NaN\"", "a must be a finite number; got \"NaN\".")]
    [InlineData("number", "{}", "a must be a finite number; got an object.")]
    [InlineData("boolean", "\"yes\"", "a must be a boolean, unquoted true or false; got \"yes\".")]
    [InlineData("boolean", "1", "a must be a boolean, unquoted true or false; got a number.")]
    [InlineData("string", "7", "a must be a string; got a number.")]
    [InlineData("string", "[]", "a must be a string; got an array.")]
    [InlineData("string", "\"\\uD800\"", "a must be a string; got a string that is not valid text.")]
    public void An_unreadable_value_is_refused(string form, string value, string start)
    {
        Assert.False(McpArgs.TryReadable(Of(value), "a", form, out var error));
        Assert.StartsWith(start, error, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was changed.", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-207 AC13] a refusal echoes no more of a sent value than Echo allows")]
    public void A_refusal_caps_its_echo()
    {
        var sent = new string('z', 500);

        McpArgs.TryReadable(Of("\"" + sent + "\""), "a", "integer", out var error);

        Assert.Contains(McpArgs.Echo(sent), error, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('z', 81), error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-207 AC11] a form TryReadable does not know is the caller's error, not a verdict")]
    public void An_unknown_form_throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => McpArgs.TryReadable(Of("1"), "a", "date", out _));

    [Theory(DisplayName = "[APIL-207 AC13] TryGuidSet keeps absent, null and empty as they are")]
    [InlineData("null", null)]
    [InlineData("[]", 0)]
    [InlineData("[\"aaaaaaaa-0000-0000-0000-000000000001\"]", 1)]
    public void A_guid_set_that_reads(string value, int? count)
    {
        Assert.True(McpArgs.TryGuidSet(Of(value), "a", out var set, out var error));
        Assert.Equal(count, set?.Count);
        Assert.Equal("", error);
        Assert.True(McpArgs.TryGuidSet(Of(value), "b", out var absent, out _));
        Assert.Null(absent);
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC13] TryGuidSet refuses a non-array and every element that is not a UUID "
                          + "string, by its index")]
    [InlineData("\"aaaaaaaa-0000-0000-0000-000000000001\"", "a must be an array of UUIDs; got a string.")]
    [InlineData("[null]", "a[0] must be a UUID; got a null.")]
    [InlineData("[\"\"]", "a[0] must be a UUID; got \"\".")]
    [InlineData("[\"aaaaaaaa-0000-0000-0000-000000000001\",7]", "a[1] must be a UUID; got a number.")]
    [InlineData("[\"\\uD800\"]", "a[0] must be a UUID; got a string that is not valid text.")]
    public void A_guid_set_that_does_not_read_is_refused(string value, string start)
    {
        Assert.False(McpArgs.TryGuidSet(Of(value), "a", out var set, out var error));
        Assert.Null(set);
        Assert.StartsWith(start, error, StringComparison.Ordinal);
    }
}
