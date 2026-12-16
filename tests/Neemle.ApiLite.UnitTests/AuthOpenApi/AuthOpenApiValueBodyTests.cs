using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiValueBodyTests
{
    private const string Json = """
        namespace V
        {
            public record struct Point(int X, int Y);
            public struct Size { public int W { get; set; } public int H { get; set; } }
            [ApiController("")]
            public class C
            {
                [Post("p")] public Task<IResult> P(Point body) => Task.FromResult(Results.Text(body.X + "," + body.Y));
                [Post("s")] public Task<IResult> S(Size body) => Task.FromResult(Results.Text(body.W + "x" + body.H));
                [Post("n")] public Task<IResult> N(Point? body) =>
                    Task.FromResult(Results.Text(body is null ? "none" : body.Value.X + "," + body.Value.Y));
            }
        }
        """;

    private const string Stj = """
        namespace V
        {
            public record struct Point(int X, int Y);
            public struct Size { public int W { get; set; } public int H { get; set; } }
            [JsonSerializable(typeof(Point))] [JsonSerializable(typeof(Size))] [JsonSerializable(typeof(Point?))]
            public partial class Wire : JsonSerializerContext { }
            [ApiController("")]
            public class C
            {
                [Post("p")] public Task<IResult> P(Point body) => Task.FromResult(Results.Text(body.X + "," + body.Y));
                [Post("s")] public Task<IResult> S(Size body) => Task.FromResult(Results.Text(body.W + "x" + body.H));
                [Post("n")] public Task<IResult> N(Point? body) =>
                    Task.FromResult(Results.Text(body is null ? "none" : body.Value.X + "," + body.Value.Y));
            }
        }
        """;

    private static readonly Lazy<Assembly> JsonLite = new(() => AuthOpenApiRuntime.Build(Json));
    private static readonly Lazy<Assembly> SystemTextJson = new(() => AuthOpenApiRuntime.Build(Stj, stj: true));

    private static Assembly Of(bool stj) => stj ? SystemTextJson.Value : JsonLite.Value;

    private static string Point(bool stj) => stj ? """{"X":1,"Y":2}""" : """{"x":1,"y":2}""";

    private static string Size(bool stj) => stj ? """{"W":3,"H":4}""" : """{"w":3,"h":4}""";

    [Theory(DisplayName = "[UC-030] [APIL-131 D8] a struct body builds and is bound from the request, under json.lite "
                          + "and under stj")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_struct_body_binds(bool stj)
    {
        Assert.Equal((200, "1,2"), await AuthOpenApiRuntime.Call(Of(stj), "p", "POST", Point(stj)));
        Assert.Equal((200, "3x4"), await AuthOpenApiRuntime.Call(Of(stj), "s", "POST", Size(stj)));
        Assert.Equal((200, "1,2"), await AuthOpenApiRuntime.Call(Of(stj), "n", "POST", Point(stj)));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D8] an empty body, text that is not JSON and a JSON null are refused 400 "
                          + "for a struct body")]
    [InlineData(false, "", "invalid JSON body")]
    [InlineData(false, "{", "invalid JSON body")]
    [InlineData(false, "null", "invalid JSON body")]
    [InlineData(true, "", "invalid JSON body")]
    [InlineData(true, "{", "invalid JSON body")]
    [InlineData(true, "null", "invalid JSON body")]
    public async Task A_struct_body_is_never_missing(bool stj, string body, string refusal)
    {
        var answer = await AuthOpenApiRuntime.Call(Of(stj), "p", "POST", body);

        Assert.Equal((400, "{\"error\":\"" + refusal + "\"}"), answer);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D8] a nullable struct body keeps its null check: a JSON null is "
                          + "refused 400")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_nullable_struct_body_still_refuses_null(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(Of(stj), "n", "POST", "null");

        Assert.Equal((400, "{\"error\":\"request body required\"}"), answer);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D8] the document of a struct body lists the members and validates")]
    [InlineData(false)]
    [InlineData(true)]
    public void The_document_describes_the_struct(bool stj)
    {
        var document = SecOpenApi.Document(Of(stj));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(document);
        var schemas = parsed.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal(["Point", "Size"], schemas.EnumerateObject().Select(s => s.Name).Order().ToArray());
        Assert.Equal(2, schemas.GetProperty("Point").GetProperty("properties").EnumerateObject().Count());
    }
}
