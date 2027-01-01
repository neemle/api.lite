using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestShapeFieldTests
{
    private const string Types = """
        public sealed record Line(string Label);
        public record struct Point(int X, int Y);
        public sealed record Draft(
            string Title,
            [property: JsonPropertyName("renamed_to")] string Was,
            [property: WireIgnore] string? Dropped,
            Line Main,
            List<Line> Others);

        #nullable disable
        public sealed record Loose(string Label);
        #nullable enable
        """;

    private const string Actions = """
        [Post("save/{id}")]
        public Task<Outcome<Line>> Save(
            Guid id, [CurrentUser] Guid user, Draft draft, HttpContext context, CancellationToken token,
            string? search, int page) => null!;

        [Post("point")] public Task<Outcome<Line>> Struct(Point point) => null!;
        [Post("nullable")] public Task<Outcome<Line>> Nullable(Line? line) => null!;
        [Post("nstruct")] public Task<Outcome<Line>> NullableStruct(Point? point) => null!;
        [Post("wrapped")] public Task<Outcome<Line>> Wrapped(Optional<Line> line) => null!;
        [Post("list")] public Task<Outcome<Line>> Items(List<Line> lines) => null!;
        [Post("map")] public Task<Outcome<Line>> Map(Dictionary<string, Line> byKey) => null!;
        [Post("scalar")] public Task<Outcome<Line>> Scalar(uint count) => null!;
        [Post("enum")] public Task<Outcome<Line>> Choice(DayOfWeek day) => null!;
        [Post("json")] public Task<Outcome<Line>> Raw(JsonElement document) => null!;

        #nullable disable
        [Post("loose")] public Task<Outcome<Line>> Oblivious(Loose loose) => null;
        #nullable enable
        """;

    private static readonly CSharpCompilation Compilation = WireShapeFixture.Compile(Types, Actions);

    [Fact(DisplayName = "[APIL-269] AC1 AC2 each route and query parameter is a field and a body object that takes no "
        + "null is its members, in parameter order; what the server supplies is no field")]
    public void A_body_object_is_flattened_among_the_parameters()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Save");

        Assert.Equal(
            [
                "id Route id",
                "title Body title",
                "renamed_to Body renamed_to",
                "main Body main",
                "others Body others",
                "search Query search",
                "page Query page",
            ],
            RequestShapeFixture.Spelt(shape));
        Assert.Empty(shape.Reasons);
    }

    [Fact(DisplayName = "[APIL-269] AC2 a field carries the parameter it comes from and, for a body, what is said of "
        + "the member on the wire")]
    public void A_field_keeps_what_is_known_of_it()
    {
        var fields = RequestShapeFixture.Read(Compilation, "Save").Fields;

        var id = Assert.Single(fields, field => field.Name == "id");
        Assert.Equal(("id", "guid"), (id.Parameter!.Name, id.Parameter.QueryType));
        Assert.Null(id.Member);
        Assert.True(Assert.Single(fields, field => field.Name == "search").Parameter!.Optional);
        var others = Assert.Single(fields, field => field.Name == "others");
        Assert.Equal("draft", others.Parameter!.Name);
        Assert.Equal("[@Line]", WireShapeFixture.Spelt(others.Member!.Value));
    }

    [Fact(DisplayName = "[APIL-269] AC1 a struct body that takes no null is its members")]
    public void A_struct_body_is_flattened()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Struct");

        Assert.Equal(["x Body x", "y Body y"], RequestShapeFixture.Spelt(shape));
    }

    [Theory(DisplayName = "[APIL-269] AC1 any other body is one field named after the parameter, under no member")]
    [InlineData("Nullable", "line")]
    [InlineData("NullableStruct", "point")]
    [InlineData("Wrapped", "line")]
    [InlineData("Items", "lines")]
    [InlineData("Map", "byKey")]
    [InlineData("Scalar", "count")]
    [InlineData("Choice", "day")]
    [InlineData("Raw", "document")]
    [InlineData("Oblivious", "loose")]
    public void Any_other_body_is_one_field(string action, string name)
    {
        var shape = RequestShapeFixture.Read(Compilation, action);

        Assert.Equal([name + " Body *"], RequestShapeFixture.Spelt(shape));
        var field = Assert.Single(shape.Fields);
        Assert.Equal(name, field.Member!.Name);
        Assert.Empty(shape.Reasons);
    }
}
