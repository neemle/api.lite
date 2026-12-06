using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-61: the two names the generators give a type live in SymbolNames, apart from the body graph. MetadataName is
// what a compilation resolves; CodecName is what the codec compares a configured attribute name with.
[Trait("Layer", "Unit")]
public sealed class SymbolNamesTests
{
    private const string Source = """
        public sealed class Plain { }
        namespace Outer.Inner
        {
            public sealed class Box<T> { public sealed class Nested<U, V> { } }
        }
        namespace @event
        {
            public static class Holder { public sealed class HideAttribute { } }
        }
        """;

    private static INamedTypeSymbol Type(string metadataName) =>
        GeneratorCompileHarness.Compile("SymbolNames", Source, GeneratorCompileHarness.PlatformReferences())
            .GetTypeByMetadataName(metadataName)!;

    [Theory(DisplayName = "the metadata name is the name a compilation resolves, and the codec's name is the same "
                          + "raw name, a keyword namespace written without the @")]
    [InlineData("Plain", "Plain", "Plain")]
    [InlineData("Outer.Inner.Box`1", "Outer.Inner.Box`1", "Outer.Inner.Box`1")]
    [InlineData("Outer.Inner.Box`1+Nested`2", "Outer.Inner.Box`1+Nested`2", "Outer.Inner.Box`1+Nested`2")]
    [InlineData("event.Holder+HideAttribute", "event.Holder+HideAttribute", "event.Holder+HideAttribute")]
    public void The_two_names_of_a_type(string resolved, string metadataName, string codecName)
    {
        var type = Type(resolved);

        Assert.Equal(metadataName, SymbolNames.MetadataName(type));
        Assert.Equal(codecName, SymbolNames.CodecName(type));
        Assert.Equal(SymbolNames.MetadataName(type), BodyGraph.MetadataName(type));
    }
}
