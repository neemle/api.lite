using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestShapeBoundaryTests
{
    private const string Types = """
        public sealed record Draft([property: GrpcField(7)] string Title, string Note);
        """;

    private const string Actions = """
        [Post("save/{id}")]
        public Task<Outcome<Draft>> Save([GrpcField(3)] Guid id, [GrpcField(4)] string? q, Draft draft) => null!;

        [Post("list")] public Task<Outcome<Draft>> Items([GrpcField(9)] List<int> numbers) => null!;
        """;

    [Fact(DisplayName = "[APIL-269] AC2 a number pinned on a parameter, on a member or on a whole body is the field's")]
    public void A_pinned_number_follows_its_field()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        Assert.Equal(
            new int?[] { 3, 4, 7, null },
            RequestShapeFixture.Read(compilation, "Save").Fields.Select(field => field.Number));
        Assert.Equal(9, Assert.Single(RequestShapeFixture.Read(compilation, "Items").Fields).Number);
    }

    [Fact(DisplayName = "[APIL-269] AC4 two reads of an action, from two compilations, are equal values")]
    public void The_shape_is_a_value()
    {
        var first = RequestShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save");
        var second = RequestShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save");

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, RequestShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Items"));
    }

    [Fact(DisplayName = "[APIL-269] AC4 nothing the shape's types hold is a Roslyn type")]
    public void The_shape_holds_no_symbol()
    {
        var held = new HashSet<Type>();
        Reach(typeof(RequestShape), held);

        Assert.Contains(typeof(RequestShape.Field), held);
        Assert.Contains(typeof(Operation.Parameter), held);
        Assert.Contains(typeof(WireShape.Member), held);
        Assert.DoesNotContain(typeof(object), held);
        Assert.DoesNotContain(
            held, type => type.Namespace!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[APIL-269] AC4 the source names no protocol and writes no code")]
    public void The_source_names_no_protocol()
    {
        var source = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "RequestShape.cs"));

        Assert.DoesNotMatch("(?i)grpc|protobuf|soap|wsdl|websocket|mcp", source);
        Assert.DoesNotMatch("Microsoft\\.CodeAnalysis|ISymbol|ITypeSymbol", source);
        Assert.DoesNotMatch("AddSource|SourceProductionContext|SyntaxFactory|CSharpComposer|Activator", source);
    }

    // The types of the fields, and of the arguments of a generic type; only the generator's own types are walked into.
    private static void Reach(Type type, HashSet<Type> held)
    {
        if (!held.Add(type)) return;
        foreach (var argument in type.GetGenericArguments()) Reach(argument, held);
        if (type.Assembly != typeof(RequestShape).Assembly) return;
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var field in type.GetFields(Fields)) Reach(field.FieldType, held);
    }
}
