using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeBoundaryTests
{
    private const string Types = """
        public sealed record Line(string Label);
        public sealed record Draft(string Title, List<Line> Lines, Dictionary<string, Line> ByKey);
        """;

    private const string Actions = """
        [Post("save")] public Task<Outcome<Draft>> Save(Draft draft) => null!;
        [Post("line")] public Task<Outcome<Line>> One(Line line) => null!;
        """;

    [Fact(DisplayName = "[APIL-222] AC5 two reads of an action, from two compilations, are equal values")]
    public void The_shape_is_a_value()
    {
        var first = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), "Save");
        var second = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), "Save");

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), "One"));
    }

    [Fact(DisplayName = "[APIL-222] AC5 nothing the shape's types hold is a Roslyn type")]
    public void The_shape_holds_no_symbol()
    {
        var held = new HashSet<Type>();
        Reach(typeof(WireShape), held);

        Assert.Contains(typeof(WireShape.Message), held);
        Assert.Contains(typeof(WireShape.Value), held);
        Assert.DoesNotContain(typeof(object), held);
        Assert.DoesNotContain(
            held, type => type.Namespace!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-222] AC5 the walk's source names no protocol, reads nothing of the argument plan and "
        + "writes no code")]
    public void The_source_names_no_protocol()
    {
        var source = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "WireShape.cs"));

        Assert.DoesNotMatch("(?i)grpc|protobuf|soap|wsdl|websocket|mcp", source);
        Assert.DoesNotMatch("ArgumentPlan", source);
        Assert.DoesNotMatch("AddSource|SourceProductionContext|SyntaxFactory|CSharpComposer|Activator", source);
    }

    // The types of the fields, and of the arguments of a generic type; only the generator's own types are walked into.
    private static void Reach(Type type, HashSet<Type> held)
    {
        if (!held.Add(type)) return;
        foreach (var argument in type.GetGenericArguments()) Reach(argument, held);
        if (type.Assembly != typeof(WireShape).Assembly) return;
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var field in type.GetFields(Fields)) Reach(field.FieldType, held);
    }
}
