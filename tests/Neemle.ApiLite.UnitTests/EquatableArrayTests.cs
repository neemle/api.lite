using System.Collections;
using System.Collections.Immutable;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): EquatableArray compares by its elements, which is what stops a pipeline stage from
// running again for a model that was read again to the same value. Every comparison, the hash that agrees with it, the
// default value (which reads as empty) and the enumerations are asserted on the struct directly.
[Trait("Layer", "Unit")]
public sealed class EquatableArrayTests
{
    private static EquatableArray<string?> Of(params string?[] items) => ImmutableArray.Create(items);

    [Fact(DisplayName = "the default value reads as empty and says so, the empty value is empty and not default")]
    public void Default_and_empty_are_told_apart()
    {
        var none = default(EquatableArray<string>);

        Assert.True(none.IsDefault);
        Assert.True(none.IsDefaultOrEmpty);
        Assert.Equal((0, 0), (none.Length, none.Count));
        Assert.False(EquatableArray<string>.Empty.IsDefault);
        Assert.True(EquatableArray<string>.Empty.IsEmpty);
        Assert.True(EquatableArray<string>.Empty.IsDefaultOrEmpty);
        Assert.False(Of("a").IsEmpty);
        Assert.False(Of("a").IsDefaultOrEmpty);
    }

    [Fact(DisplayName = "the length, the count and the indexer follow the elements")]
    public void Elements_are_read_by_index()
    {
        var two = Of("a", "b");

        Assert.Equal((2, 2), (two.Length, two.Count));
        Assert.Equal(("a", "b"), (two[0], two[1]));
    }

    [Fact(DisplayName = "two arrays are equal when their elements are, whichever instance holds them")]
    public void Equal_elements_are_equal()
    {
        Assert.True(Of("a", "b").Equals(Of("a", "b")));
        Assert.True(Of("a", "b") == Of("a", "b"));
        Assert.False(Of("a", "b") != Of("a", "b"));
        Assert.True(Of().Equals(Of()));
        Assert.True(Of("a", null).Equals(Of("a", null)));
    }

    [Fact(DisplayName = "an array that differs by one element, by length (either way round) or by order is not equal")]
    public void A_difference_is_not_equal()
    {
        Assert.False(Of("a", "b").Equals(Of("a", "c")));
        Assert.False(Of("a").Equals(Of("a", "b")));
        Assert.False(Of("a", "b").Equals(Of("a")));
        Assert.False(Of("a", "b").Equals(Of("b", "a")));
        Assert.True(Of("a", "b") != Of("a"));
        Assert.False(Of("a", null).Equals(Of("a", "")));
    }

    [Fact(DisplayName = "a default array equals only a default array, never an empty one")]
    public void Default_equals_only_default()
    {
        var none = default(EquatableArray<string?>);

        Assert.True(none.Equals(default));
        Assert.False(none.Equals(Of()));
        Assert.False(Of().Equals(none));
        Assert.False(none.Equals(Of("a")));
        Assert.True(none == default);
    }

    [Fact(DisplayName = "an object is equal only when it is an equal array: "
                        + "a string, a null and another array are not")]
    public void Equality_with_an_object()
    {
        object same = Of("a");

        Assert.True(Of("a").Equals(same));
        Assert.False(Of("a").Equals((object)"a"));
        Assert.False(Of("a").Equals(null));
        Assert.False(Of("a").Equals((object)Of("b")));
        Assert.False(Of("a").Equals((object)EquatableArray<int>.Empty));
    }

    [Fact(DisplayName = "equal arrays hash alike, a default array hashes to 0, a null element is hashed as 0 and "
                        + "does not throw, and order and content change the hash")]
    public void The_hash_agrees_with_equality()
    {
        Assert.Equal(Of("a", "b").GetHashCode(), Of("a", "b").GetHashCode());
        Assert.Equal(0, default(EquatableArray<string?>).GetHashCode());
        Assert.NotEqual(Of("a", "b").GetHashCode(), Of("b", "a").GetHashCode());
        Assert.NotEqual(Of("a").GetHashCode(), Of("b").GetHashCode());
        Assert.Equal(Of("a", null).GetHashCode(), Of("a", null).GetHashCode());
        Assert.NotEqual(Of("a", null).GetHashCode(), Of("a", "x").GetHashCode());
        Assert.Equal(17, Of().GetHashCode());
    }

    [Fact(DisplayName = "the array enumerates its elements in order, through both interfaces; a default array "
                        + "enumerates none")]
    public void The_array_enumerates()
    {
        IEnumerable plain = Of("a", "b");

        Assert.Equal("a,b", string.Join(",", Of("a", "b")));
        var seen = new List<object?>();
        foreach (var item in plain) seen.Add(item);
        Assert.Equal("a,b", string.Join(",", seen));
        Assert.Empty(default(EquatableArray<string>));
        Assert.False(((IEnumerable)default(EquatableArray<string>)).GetEnumerator().MoveNext());
    }

    [Fact(DisplayName = "the conversions to and from ImmutableArray keep the elements, and a collection expression "
                        + "builds an array that equals the one made by hand")]
    public void The_conversions_keep_the_elements()
    {
        ImmutableArray<int> plain = ImmutableArray.Create(1, 2);
        EquatableArray<int> wrapped = plain;
        EquatableArray<int> built = [1, 2];
        ImmutableArray<int> back = built;

        Assert.Equal(wrapped, built);
        Assert.Equal("1,2", string.Join(",", back));
        Assert.Empty((ImmutableArray<int>)EquatableArray<int>.Empty);
    }
}
