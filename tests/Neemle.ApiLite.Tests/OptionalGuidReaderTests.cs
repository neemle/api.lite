using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class OptionalGuidReaderTests
{
    private static readonly Guid Parent = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Checkpoint = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static bool Read(string argumentsJson, string name, out Guid? value, out string error)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        return McpArgs.TryGuid(doc.RootElement, name, out value, out error);
    }

    [Fact]
    public void Both_reference_fields_supplied_are_read()
    {
        const string sent = "{\"parentId\":\"11111111-1111-1111-1111-111111111111\","
                          + "\"checkpointId\":\"22222222-2222-2222-2222-222222222222\"}";

        Assert.True(Read(sent, "parentId", out var parent, out var error), error);
        Assert.Equal("", error);
        Assert.Equal(Parent, parent);

        Assert.True(Read(sent, "checkpointId", out var checkpoint, out error), error);
        Assert.Equal(Checkpoint, checkpoint);
    }


    [Fact]
    public void Each_reference_field_is_wired_independently_of_the_other()
    {
        Assert.True(Read(
            $$"""{"parentId":"{{Parent}}"}""", "parentId", out var parent, out _));
        Assert.Equal(Parent, parent);
        Assert.True(Read(
            $$"""{"parentId":"{{Parent}}"}""", "checkpointId", out var absentCheckpoint, out _));
        Assert.Null(absentCheckpoint);

        Assert.True(Read(
            $$"""{"checkpointId":"{{Checkpoint}}"}""", "checkpointId", out var checkpoint, out _));
        Assert.Equal(Checkpoint, checkpoint);
        Assert.True(Read(
            $$"""{"checkpointId":"{{Checkpoint}}"}""", "parentId", out var absentParent, out _));
        Assert.Null(absentParent);
    }


    [Fact]
    public void Neither_field_supplied_leaves_both_unset_and_succeeds()
    {
        Assert.True(Read(
            """{"title":"no refs here"}""", "parentId", out var parent, out var error));
        Assert.Equal("", error);
        Assert.Null(parent);

        Assert.True(Read(
            """{"title":"no refs here"}""", "checkpointId", out var checkpoint, out _));
        Assert.Null(checkpoint);
    }


    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("11111111-1111-1111-1111-11111111111")]
    [InlineData("REF-110")]
    public void A_malformed_parentId_is_rejected_by_name_and_nothing_is_assigned(string bad)
    {
        var ok = Read(
            JsonSerializer.Serialize(new Dictionary<string, string> { ["parentId"] = bad }),
            "parentId", out var parent, out var error);

        Assert.False(ok);
        Assert.Contains("parentId", error, StringComparison.Ordinal);
        Assert.Null(parent);
    }


    [Fact]
    public void A_malformed_checkpointId_is_rejected_by_name()
    {
        Assert.False(Read(
            """{"checkpointId":"nope"}""", "checkpointId", out var checkpoint, out var error));
        Assert.Contains("checkpointId", error, StringComparison.Ordinal);
        Assert.Null(checkpoint);
    }


    [Theory]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void A_non_string_reference_value_is_rejected_rather_than_silently_clearing_the_field(string rawJson)
    {
        var ok = Read(
            $$"""{"parentId":{{rawJson}}}""", "parentId", out var parent, out var error);

        Assert.False(ok);
        Assert.Contains("parentId", error, StringComparison.Ordinal);
        Assert.Null(parent);
    }


    [Fact]
    public void Json_null_keeps_and_the_empty_string_clears_exactly_as_before()
    {
        Assert.True(Read(
            """{"parentId":null,"checkpointId":null}""", "parentId", out var nulled, out _));
        Assert.Null(nulled);

        Assert.True(Read(
            """{"parentId":"","checkpointId":""}""", "parentId", out var cleared, out _));
        Assert.Null(cleared);
        Assert.True(Read(
            """{"parentId":"","checkpointId":""}""", "checkpointId", out var clearedCheckpoint, out _));
        Assert.Null(clearedCheckpoint);
    }


}
