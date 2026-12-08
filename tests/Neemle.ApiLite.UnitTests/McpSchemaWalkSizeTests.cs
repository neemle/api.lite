using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): how the schema walk judges that a generic record contains itself with a growing type
// argument: by the size of the type, which counts a type argument that is an array by its element and one that is a
// type parameter, or any other type, as one.
[Trait("Layer", "Unit")]
public sealed class McpSchemaWalkSizeTests
{
    private const string Source = """
        public sealed class Box<T> { }
        public sealed class Holder<T>
        {
            public Box<int> Plain = null!;
            public Box<int[]> Array = null!;
            public Box<T> Open = null!;
            public Box<Box<int>> Nested = null!;
        }
        """;

    private static string? Refusal(string held, string asked)
    {
        var compilation = GeneratorCompileHarness.Compile("Size", Source, GeneratorCompileHarness.PlatformReferences());
        var holder = compilation.GetTypeByMetadataName("Holder`1")!;
        INamedTypeSymbol Of(string name) =>
            (INamedTypeSymbol)holder.GetMembers(name).OfType<IFieldSymbol>().Single().Type;
        var walk = new McpSchemaWalk(new McpSchemaSettings("", []));
        walk.Stack.Add(Of(held));

        return walk.Refusal(Of(asked));
    }

    [Theory(DisplayName = "a type is refused when a type of its definition on the stack is smaller, an array "
                          + "argument counted by its element, and not when it is no larger")]
    [InlineData("Plain", "Array", true)]
    [InlineData("Plain", "Nested", true)]
    [InlineData("Plain", "Open", false)]
    [InlineData("Array", "Plain", false)]
    [InlineData("Plain", "Plain", true)]
    public void Growth_is_the_size_of_the_type(string held, string asked, bool refused)
    {
        var refusal = Refusal(held, asked);

        if (!refused) Assert.Null(refusal);
        else if (held == asked) Assert.Contains("contains itself.", refusal);
        else Assert.Contains("growing type argument", refusal);
    }
}
