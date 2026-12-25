using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiCodecEnumTests
{
    private const string Source = """
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.JsonLite;
        namespace Codec
        {
            public class Hue : JsonConverter<Custom>
            {
                public override Custom Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                    Custom.Red;
                public override void Write(Utf8JsonWriter writer, Custom value, JsonSerializerOptions options) { }
            }
            [JsonConverter(typeof(Hue))] public enum Custom { Red, DarkGreen }
            [JsonConverter(typeof(JsonNumberEnumConverter<Counted>))] public enum Counted { Red, DarkGreen }
            public class Body
            {
                [JsonLiteStringEnum] public Custom Marked { get; set; }
                [JsonLiteStringEnum] public Custom? Maybe { get; set; }
                [JsonConverter(typeof(JsonStringEnumConverter))] public Custom Spelled { get; set; }
                [JsonLiteStringEnum] public Counted Named { get; set; }
                public Counted Plain { get; set; }
                public Custom Own { get; set; }
            }
            [Neemle.ApiLite.ApiController("")]
            public class C
            {
                [Neemle.ApiLite.Post("a")]
                public Task<IResult> Run(Body body) => Task.FromResult(Results.Text(
                    body.Marked + "|" + body.Maybe + "|" + body.Spelled + "|" + body.Named + "|" + body.Plain));
            }
        }
        """;

    private static Assembly Built(string style)
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteEnumStyle"] = style,
        });
        var compilation = GeneratorCompileHarness.Compile(
            "Codec", Source, GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static string Documented(Assembly assembly)
    {
        using var parsed = JsonDocument.Parse(Component(SecOpenApi.Document(assembly), "Body"));
        return string.Join(",", parsed.RootElement.GetProperty("properties").EnumerateObject().Select(
            m => m.Name + ":" + (m.Value.TryGetProperty("type", out var type) ? type.GetString() : "{}")));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under the default path a string-enum member is a string whatever "
                          + "converter its enum carries, and a number enum converter leaves the codec's form")]
    [InlineData("", "integer", "1")]
    [InlineData("String", "string", "\"DarkGreen\"")]
    public async Task The_codec_form_of_an_enum_is_documented(string style, string plain, string sent)
    {
        var assembly = Built(style);

        Assert.Equal(
            "marked:string,maybe:string,spelled:string,named:string,plain:" + plain + ",own:{}", Documented(assembly));
        Assert.Equal(
            "DarkGreen|DarkGreen|DarkGreen|DarkGreen|DarkGreen",
            await Posted(
                assembly,
                "{\"marked\":\"DarkGreen\",\"maybe\":\"DarkGreen\",\"spelled\":\"DarkGreen\",\"named\":\"DarkGreen\","
                + "\"plain\":" + sent + ",\"own\":" + sent + "}"));
    }
}
