using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the body graph over roots that are not plain classes: an array (it is no type
// definition itself, its element is reached through it), a nullable struct (it stands for its struct) and an interface
// (it has no base type to follow).
[Trait("Layer", "Unit")]
public sealed class BodyGraphShapesTests
{
    private const string Source = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace B
        {
            public interface IPayload { string? Name { get; } }
            public sealed class Item { public int N { get; set; } }
            public struct Slot { public int V { get; set; } }
            [ApiController("x")]
            public sealed class X
            {
                [Get("a")] public Task<Outcome<Item[]>> A() => throw new System.NotImplementedException();
                [Get("b")] public Task<Outcome<IPayload>> B() => throw new System.NotImplementedException();
                [Get("c")] public Task<Outcome<Slot?>> C() => throw new System.NotImplementedException();
            }
        }
        """;

    private static string[] Names(IEnumerable<ISymbol> types) => [.. types.Select(t => t.ToDisplayString())];

    [Fact(DisplayName = "an array root is no codec root but its element is reached, a nullable struct is its struct, "
                        + "and an interface is reached with no base to follow")]
    public void Roots_of_other_shapes_are_followed()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Shapes", Source, GeneratorCompileHarness.PlatformReferences());

        var graph = BodyGraph.Of(compilation, ApiLiteBindings.Default, [], default);

        Assert.Equal(["B.IPayload", "B.Slot"], Names(graph.CodecRoots));
        Assert.Equal(["B.IPayload", "B.Item", "B.Slot"], Names(graph.Types));
        Assert.Empty(graph.McpShapes);
    }
}
