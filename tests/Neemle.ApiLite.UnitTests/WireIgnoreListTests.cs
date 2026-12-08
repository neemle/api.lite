using System.Collections.Immutable;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): the ignore names of a build are a list: they count, index, enumerate and convert
// to the array the readers of a codec take, in the order the codec reads them.
[Trait("Layer", "Unit")]
public sealed class WireIgnoreListTests
{
    private static readonly WireIgnore Ignore = new(["first", "second", "third"], true);

    [Fact(DisplayName = "the ignore names are a read-only list that counts, indexes and enumerates them in order")]
    public void The_names_are_a_list()
    {
        IReadOnlyList<string> list = Ignore;

        Assert.Equal(3, list.Count);
        Assert.Equal("first", list[0]);
        Assert.Equal("third", list[2]);
        Assert.Equal(["first", "second", "third"], list);
        Assert.Equal(["first", "second", "third"], ((System.Collections.IEnumerable)list).Cast<string>());
    }

    [Fact(DisplayName = "the ignore names convert to the array a reader of the codec takes, and say how an override "
                        + "chain is read")]
    public void The_names_convert()
    {
        ImmutableArray<string> array = Ignore;

        Assert.Equal(["first", "second", "third"], array.ToArray());
        Assert.True(Ignore.PerDeclaration);
        Assert.False(WireIgnore.Default.PerDeclaration);
    }
}
