using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class FieldObjectValueTests
{
    private static FieldObjectValue Place(params (string Name, object Value)[] members) =>
        new(members.Select(m => new KeyValuePair<string, object?>(m.Name, m.Value)));

    [Theory(DisplayName = "TryBind refuses a nested member, an array, a null member and a non-object, naming the member where there is one")]
    [InlineData("{\"lat\":1,\"inner\":{\"a\":1}}", "\"inner\"")]
    [InlineData("{\"lat\":1,\"inner\":[1]}", "\"inner\"")]
    [InlineData("{\"lat\":1,\"inner\":null}", "\"inner\"")]
    [InlineData("[1,2]", "not a JSON object")]
    [InlineData("\"text\"", "not a JSON object")]
    public void TryBind_refuses_what_is_not_an_object_of_scalars(string json, string named)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.False(FieldObjectValue.TryBind(doc.RootElement, out var value, out var why));
        Assert.Null(value);
        Assert.Contains(named, why, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the carrier refuses a member that is not a string, a number or a boolean, and a repeated member name")]
    public void The_constructor_refuses_what_it_cannot_carry()
    {
        Assert.Throws<ArgumentException>(() => Place(("a", new object())));
        Assert.Throws<ArgumentException>(() => new FieldObjectValue([new("a", null)]));
        Assert.Throws<ArgumentException>(() => Place(("a", 1d), ("a", 2d)));
    }

    [Fact(DisplayName = "TryBind binds an object of scalars, its members in ordinal order")]
    public void TryBind_binds_an_object_of_scalars_in_ordinal_order()
    {
        using var doc = JsonDocument.Parse("{\"b\":true,\"a\":\"x\",\"c\":2.5}");

        Assert.True(FieldObjectValue.TryBind(doc.RootElement, out var value, out var why));
        Assert.Null(why);
        Assert.Equal(["a", "b", "c"], value!.Members.Select(m => m.Key).ToArray());
    }

}
