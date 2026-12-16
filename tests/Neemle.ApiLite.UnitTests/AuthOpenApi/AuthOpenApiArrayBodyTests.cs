using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiArrayBodyTests
{
    private const string Source = """
        namespace A
        {
            public class Item { public string Sku { get; set; } }
            public record struct Spot(int X);
            [JsonSerializable(typeof(Item[]))] [JsonSerializable(typeof(List<List<Item>>))]
            [JsonSerializable(typeof(Dictionary<string, Item>))] [JsonSerializable(typeof(Spot?))]
            [JsonSerializable(typeof(List<Item>))] [JsonSerializable(typeof(int[][]))]
            public partial class Wire : JsonSerializerContext { }
            [ApiController("")]
            public class C
            {
                [Post("a")] public Task<IResult> Arr(Item[] body) =>
                    Task.FromResult(Results.Text(string.Join("|", body.Select(i => i.Sku))));
                [Post("l")] public Task<IResult> Lst(List<Item> body) =>
                    Task.FromResult(Results.Text(string.Join("|", body.Select(i => i.Sku))));
                [Post("ll")] public Task<IResult> Nested(List<List<Item>> body) =>
                    Task.FromResult(Results.Text(
                        string.Join("|", body.Select(l => string.Join(",", l.Select(i => i.Sku))))));
                [Post("d")] public Task<IResult> Dict(Dictionary<string, Item> body) =>
                    Task.FromResult(Results.Text(string.Join("|", body.Select(p => p.Key + "=" + p.Value.Sku))));
                [Post("n")] public Task<IResult> Maybe(Spot? body) =>
                    Task.FromResult(Results.Text(body is null ? "none" : "x" + body.Value.X));
                [Post("j")] public Task<IResult> Jagged(int[][] body) =>
                    Task.FromResult(Results.Text(string.Join("|", body.Select(r => r.Length))));
            }
        }
        """;

    private static readonly Lazy<Assembly> Host = new(() => AuthOpenApiRuntime.Build(Source, stj: true));

    [Theory(DisplayName = "[UC-030] [APIL-131 D9] under stj an array, a nested list, a dictionary, a nullable struct "
                          + "and a jagged array body build with the real System.Text.Json generator and are read")]
    [InlineData("a", """[{"Sku":"a"},{"Sku":"b"}]""", "a|b")]
    [InlineData("l", """[{"Sku":"a"}]""", "a")]
    [InlineData("ll", """[[{"Sku":"a"},{"Sku":"b"}],[{"Sku":"c"}]]""", "a,b|c")]
    [InlineData("d", """{"k":{"Sku":"a"},"m":{"Sku":"b"}}""", "k=a|m=b")]
    [InlineData("n", """{"X":4}""", "x4")]
    [InlineData("j", "[[1,2],[3]]", "2|1")]
    public async Task The_body_is_read(string route, string body, string expected)
    {
        Assert.Equal((200, expected), await AuthOpenApiRuntime.Call(Host.Value, route, "POST", body));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D9] the document states each body as an array, a map or an object and "
                          + "validates")]
    [InlineData("/a", "array")]
    [InlineData("/l", "array")]
    [InlineData("/ll", "array")]
    [InlineData("/d", "object")]
    [InlineData("/j", "array")]
    public void The_document_states_the_body(string path, string type)
    {
        var document = SecOpenApi.Document(Host.Value);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(document);
        var schema = parsed.RootElement.GetProperty("paths").GetProperty(path).GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema");

        Assert.Equal(type, schema.GetProperty("type").GetString());
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D9] the name of a body type under stj is the name the context gives it")]
    [InlineData("A.Item[]", "ItemArray")]
    [InlineData("System.Collections.Generic.List<A.Item>", "ListItem")]
    [InlineData("System.Collections.Generic.List<System.Collections.Generic.List<A.Item>>", "ListListItem")]
    [InlineData("System.Collections.Generic.Dictionary<string, A.Item>", "DictionaryStringItem")]
    [InlineData("A.Spot?", "NullableSpot")]
    [InlineData("int[][]", "Int32ArrayArray")]
    [InlineData("A.Item", "Item")]
    public void The_name_follows_the_context(string type, string name)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Names", AuthOpenApiRuntime.Usings + "namespace A { public class Item { } "
            + "public record struct Spot(int X); public class H { public void M(" + type + " p) { } } }",
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var holder = compilation.GetTypeByMetadataName("A.H")!;
        var parameter = holder.GetMembers("M").OfType<Microsoft.CodeAnalysis.IMethodSymbol>().Single().Parameters[0];

        Assert.Equal(name, ApiGenerator.BodyTypeName(parameter.Type));
    }
}
