using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// QA APIL-222, AC3 and AC4: a type that contains itself through a collection that is not expanded into members.
internal static class QaSelfCollection
{
    private const string Types = """
        public interface INode : IEnumerable<INode> { }
        public sealed record Tree(INode Root);
        public interface IBag : IReadOnlyDictionary<string, IBag> { }
        public sealed record Sack(IBag Root);
        public interface IFirst : IEnumerable<ISecond> { }
        public interface ISecond : IEnumerable<IFirst> { }
        public sealed record Pair(IFirst Root);
        """;

    internal static Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compile(string body) =>
        WireShapeFixture.Compile(Types, "[Post(\"take\")] public Task<IResult> Take(" + body + " body) => null!;");

    internal static void WireShapeEndsWithAReason(string body)
    {
        var shape = WireShapeFixture.Read(Compile(body), "Take");

        Assert.Contains(shape.Reasons, reason => reason.StartsWith("body.root", StringComparison.Ordinal));
    }
}

// The control: what REST's own generators do on the same compilations.
public sealed class QaSelfCollectionControlTests
{
    [Theory]
    [InlineData("Tree")]
    [InlineData("Sack")]
    [InlineData("Pair")]
    public void Every_rest_generator_ends_on_a_type_that_collects_itself(string body)
    {
        var generators = typeof(WireShape).Assembly.GetTypes()
            .Where(type => type.IsDefined(typeof(GeneratorAttribute), false))
            .Select(type => (IIncrementalGenerator)Activator.CreateInstance(type)!)
            .ToArray();

        var outcome = GeneratorCompileHarness.Run(QaSelfCollection.Compile(body), generators);

        Assert.True(generators.Length >= 6);
        Assert.DoesNotContain(outcome.Diagnostics, d => d.Id == "CS8785");
        Assert.Contains(outcome.Diagnostics, d => d.Id == "JSONLITE001");
    }
}

public sealed class QaEnumerableProbeTests
{
    [Fact]
    public void An_interface_that_enumerates_itself_ends_the_walk() =>
        QaSelfCollection.WireShapeEndsWithAReason("Tree");
}

public sealed class QaDictionaryProbeTests
{
    [Fact]
    public void An_interface_that_maps_to_itself_ends_the_walk() =>
        QaSelfCollection.WireShapeEndsWithAReason("Sack");
}

public sealed class QaMutualProbeTests
{
    [Fact]
    public void Two_interfaces_that_enumerate_each_other_end_the_walk() =>
        QaSelfCollection.WireShapeEndsWithAReason("Pair");
}
