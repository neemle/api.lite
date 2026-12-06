using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the object value of a configured field, its binder, its writer and its equality.
[Trait("Layer", "Unit")]
public sealed class RuntimeFieldObjectValueTests
{
    private static FieldObjectValue Of(params (string Name, object Value)[] members) =>
        new(members.Select(m => new KeyValuePair<string, object?>(m.Name, m.Value)));

    private static bool Bind(string json, out FieldObjectValue? value, out string? why) =>
        FieldObjectValue.TryBind(JsonDocument.Parse(json).RootElement, out value, out why);

    [Fact(DisplayName = "TryBind binds a false member and refuses a repeated name and a number beyond double")]
    public void TryBind_binds_and_refuses()
    {
        Assert.True(Bind("{\"f\":false,\"t\":true}", out var value, out _));
        Assert.Equal(false, value!.Members[0].Value);
        Assert.Equal(true, value.Members[1].Value);
        Assert.False(Bind("{\"a\":1,\"a\":2}", out _, out var repeated));
        Assert.Equal("member \"a\" appears more than once", repeated);
        Assert.False(Bind("{\"a\":1e999}", out _, out var big));
        Assert.Equal("member \"a\" is a JSON number outside the range this server can represent", big);
    }

    [Fact(DisplayName = "Write writes each member as the string, boolean or number it holds, in member order")]
    public void Write_writes_each_member_kind()
    {
        var value = Of(("s", "x"), ("b", true), ("n", 2.5), ("f", false));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) FieldObjectValue.Write(writer, value);

        Assert.Equal(
            "{\"b\":true,\"f\":false,\"n\":2.5,\"s\":\"x\"}", System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact(DisplayName = "two values are equal when every member name and value is, and hash alike when they are")]
    public void Equality_compares_every_member()
    {
        var one = Of(("a", 1d), ("b", "x"));
        var same = Of(("b", "x"), ("a", 1d));
        var otherValue = Of(("a", 1d), ("b", "y"));
        var otherName = Of(("a", 1d), ("c", "x"));
        var shorter = Of(("a", 1d));

        Assert.True(one.Equals(same));
        Assert.True(one.Equals((object)same));
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.False(one.Equals(otherValue));
        Assert.False(one.Equals(otherName));
        Assert.False(one.Equals(shorter));
        Assert.False(shorter.Equals(one));
        Assert.False(one.Equals((FieldObjectValue?)null));
        Assert.False(one.Equals((object)"text"));
    }
}
