using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCyclicNodesTests
{
    private static int[] Cyclic(int[] nodes, (int From, int To)[] edges)
    {
        IEnumerable<int> Next(int node) => edges.Where(edge => edge.From == node).Select(edge => edge.To);

        return [.. CyclicNodes<int>.Of(nodes, Next, EqualityComparer<int>.Default).Order()];
    }

    public static TheoryData<int[], (int, int)[], int[]> Graphs => new()
    {
        { [0], [(0, 0)], [0] },
        { [0, 1], [(0, 1), (1, 0)], [0, 1] },
        { [0, 1, 2], [(0, 1), (1, 2)], [] },
        { [0, 1, 2, 3], [(0, 1), (0, 2), (1, 3), (2, 3)], [] },
        { [0, 1, 2], [(0, 1), (1, 2), (2, 1)], [1, 2] },
        { [2, 1, 0], [(0, 1), (1, 2), (2, 1)], [1, 2] },
        { [0, 1, 2], [(0, 1), (1, 0), (1, 2)], [0, 1] },
        { [0, 1, 2, 3], [(0, 1), (1, 0), (2, 3), (3, 3)], [0, 1, 3] },
        { [0, 1, 2], [(0, 1), (1, 0), (1, 2), (2, 1)], [0, 1, 2] },
        { [0, 1, 2, 3], [(0, 1), (1, 2), (2, 0), (2, 3), (3, 3)], [0, 1, 2, 3] },
        { [], [], [] },
    };

    [Theory(DisplayName = "[UC-025] [APIL-112] the nodes on a cycle are the ones in a strong component of two or more, "
                          + "or with an edge to themselves")]
    [MemberData(nameof(Graphs))]
    public void A_node_is_on_a_cycle_when_it_can_reach_itself(int[] nodes, (int, int)[] edges, int[] expected)
    {
        Assert.Equal(expected, Cyclic(nodes, edges));
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-112] a chain and a ring of a hundred thousand nodes end, in one pass, "
                          + "with no recursion")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_very_long_graph_is_walked_iteratively(bool ring)
    {
        const int Length = 100_000;
        IEnumerable<int> Next(int node) => node + 1 < Length ? [node + 1] : ring ? [0] : [];

        var found = RunWithWatchdog(
            () => CyclicNodes<int>.Of(Enumerable.Range(0, Length), Next, EqualityComparer<int>.Default));

        Assert.Equal(ring ? Length : 0, found.Count);
    }
}
