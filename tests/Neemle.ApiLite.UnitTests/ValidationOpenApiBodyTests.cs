using System.Text.Json;
using Xunit;
using static System.StringComparison;
using Golden = Neemle.ApiLite.Tests.ValidationOpenApiGoldenTests;

namespace Neemle.ApiLite.Tests;

// APIL-119: the rule keywords of the OpenAPI body schema, published only where the server checks them.
[Trait("Layer", "Unit")]
public sealed class ValidationOpenApiBodyTests
{
    private const string Added = """
        ,
        [property: OneOf("a", "b")] string? Kind,
        [property: Pattern("^x$")] string? Tag,
        [property: Url] string? Link,
        [property: Minimum(1), Maximum(9)] int Rank,
        [property: MaxItems(2)] List<string>? Items
        """;

    private static readonly string AddedSchemas = Golden.Line("""
        "kind":{"type":"string","enum":["a","b"]},
        "tag":{"type":"string","maxLength":1000,"pattern":"^x$"},
        "link":{"type":"string","format":"uri"},
        "rank":{"type":"integer","minimum":1,"maximum":9},
        "items":{"type":"array","items":{"type":"string"},"maxItems":2}
        """);

    // The further members' record also has to carry the rank: a number with no default.
    private static readonly string AddedTail = Golden.Line("""
        },"required":["title","count","rank"]},"Note":{"type":"object","properties":{"text":{"type":"string"}}}}}}
        """);

    private static BuildProperties Publishing(string value) => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLitePublishValidation"] = value,
    });

    [Fact(DisplayName = "[UC-026] by default the newer attributes show their keywords and the three gated ones do not")]
    public void The_default_document() =>
        Assert.Equal(
            Golden.Head
            + Golden.Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer"},"extra":{"$ref":"#/components/schemas/Note"},
                """)
            + AddedSchemas + AddedTail,
            Golden.Document(Added, BuildProperties.None));

    [Fact(DisplayName = "[UC-026] ApiLitePublishValidation adds the e-mail format, minLength and maxLength")]
    public void The_published_document() =>
        Assert.Equal(
            Golden.Head
            + Golden.Line("""
                "title":{"type":"string","maxLength":10},"mail":{"type":"string","format":"email"},
                "code":{"type":"string","minLength":2},
                "count":{"type":"integer"},"extra":{"$ref":"#/components/schemas/Note"},
                """)
            + AddedSchemas + AddedTail,
            Golden.Document(Added, Publishing("true")));

    private const string Reach = """
        #nullable enable
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Reach
        {
            public sealed record Checked([property: Maximum(3)] int N);
            public sealed record Listed([property: Maximum(3)] int N);
            public sealed record Unmarked([property: Maximum(3)] int N);
            public sealed record Mapped([property: Maximum(3)] int N);
            public sealed record Element([property: Maximum(3)] int N);
            public sealed record Under([property: Maximum(3)] int N);
            public sealed record Middle([property: Valid] Under? Deeper, [property: Maximum(3)] int N);
            public sealed record Below([property: Maximum(3)] int N);
            public sealed record Both([property: Maximum(3)] int N);
            public readonly record struct Spot([property: Maximum(3)] int N);

            public sealed record Root(
                [property: Valid] Checked? One,
                [property: Valid, MaxItems(2)] List<Listed>? Many,
                Unmarked? Plain,
                Dictionary<string, Mapped>? Map,
                Middle? Middle,
                [property: Valid] Both? Shared,
                [property: Maximum(3)] int N);

            public sealed record Bare(Below? Part);

            public sealed record Other(Both? Again, [property: Maximum(3)] int N);

            public sealed class Kept : JsonConverter<string>
            {
                public override string Read(
                    ref System.Text.Json.Utf8JsonReader reader, System.Type type,
                    System.Text.Json.JsonSerializerOptions options) => "";

                public override void Write(
                    System.Text.Json.Utf8JsonWriter writer, string value,
                    System.Text.Json.JsonSerializerOptions options) => writer.WriteStringValue(value);
            }

            public sealed record Shapes(
                [property: OneOf("a")] Optional<string> Held,
                [property: Maximum(3)] Clearable<int> Cleared,
                [property: JsonConverter(typeof(Kept)), Pattern("a")] string? Opaque,
                [property: Minimum(1.5, Exclusive = true), Maximum(2.5, Exclusive = true)] double Open,
                [property: OneOf("q\"q", "b\\b", "n\nn", "c\u0001c", "s\u2028s", "{x}")] string? Hostile,
                [property: Pattern("\"\\\n\u0001\u2028\\{")] string? HostilePattern);

            [ApiController("a")]
            public sealed class FirstController
            {
                [Post("root")]
                public Task<Outcome<Checked>> Take(Root body) => null!;

                [Post("bare")]
                public Task<Outcome<Checked>> TakeBare(Bare body) => null!;

                [Post("list")]
                public Task<Outcome<Checked>> TakeList(List<Element> body) => null!;

                [Post("spot")]
                public Task<Outcome<Checked>> TakeSpot(Spot? body) => null!;

                [Post("array")]
                public Task<Outcome<Checked>> TakeArray(Element[] body) => null!;

                [Post("shapes")]
                public Task<Outcome<Checked>> TakeShapes(Shapes body) => null!;
            }

            [ApiController("b")]
            public sealed class SecondController
            {
                [Post("other")]
                public Task<Outcome<Checked>> Take(Other body) => null!;
            }
        }
        """;

    private static JsonElement Schemas(string version = "3.0.3")
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Reach", Reach, GeneratorCompileHarness.PlatformReferences()),
            new Generator.OpenApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var fragments = GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", Ordinal));
        string Constant(string name) => (string)fragments.GetField(name)!.GetRawConstantValue()!;
        var document = OpenApiDocument.Compose(
            new OpenApiInfo("t", "1", version), Constant("Paths"), Constant("Schemas"), []);
        using var parsed = JsonDocument.Parse(document);
        return parsed.RootElement.GetProperty("components").GetProperty("schemas").Clone();
    }

    private static readonly Lazy<JsonElement> Read = new(() => Schemas());

    private static JsonElement Property(string component, string property) =>
        Read.Value.GetProperty(component).GetProperty("properties").GetProperty(property);

    [Theory(DisplayName = "[SEC][UC-026] a component states its rules only where every reach of it is checked")]
    [InlineData("Root", "n", true)]
    [InlineData("Other", "n", true)]
    [InlineData("Checked", "n", true)]
    [InlineData("Listed", "n", true)]
    [InlineData("Spot", "n", true)]
    [InlineData("Unmarked", "n", false)]
    [InlineData("Mapped", "n", false)]
    [InlineData("Element", "n", false)]
    [InlineData("Middle", "n", false)]
    [InlineData("Under", "n", false)]
    [InlineData("Below", "n", false)]
    [InlineData("Both", "n", false)]
    public void Only_a_checked_reach_publishes(string component, string property, bool stated) =>
        Assert.Equal(stated, Property(component, property).TryGetProperty("maximum", out _));

    [Fact(DisplayName = "[UC-026] a collection states its own count, and Optional and Clearable the inner keywords")]
    public void Wrapped_and_counted_members()
    {
        Assert.Equal(2, Property("Root", "many").GetProperty("maxItems").GetInt32());
        Assert.Equal("a", Property("Shapes", "held").GetProperty("enum")[0].GetString());
        Assert.Equal(3, Property("Shapes", "cleared").GetProperty("maximum").GetInt32());
        Assert.Equal("""{"maxLength":1000,"pattern":"a"}""", Property("Shapes", "opaque").GetRawText());
    }

    [Fact(DisplayName = "[SEC][UC-026] hostile values and patterns decode to the declared text")]
    public void Hostile_text_is_escaped()
    {
        var values = Property("Shapes", "hostile").GetProperty("enum").EnumerateArray().Select(v => v.GetString());

        Assert.Equal(new[] { "q\"q", "b\\b", "n\nn", "c\u0001c", "s\u2028s", "{x}" }, values);
        Assert.Equal(
            "\"\\\n\u0001\u2028\\{", Property("Shapes", "hostilePattern").GetProperty("pattern").GetString());
    }

    [Fact(DisplayName = "[UC-026] an exclusive bound is a flag in 3.0 and the bound itself in 3.1")]
    public void Exclusive_bounds_by_version()
    {
        var older = Property("Shapes", "open").GetRawText();
        var newer = Schemas("3.1.0").GetProperty("Shapes").GetProperty("properties").GetProperty("open").GetRawText();

        Assert.Equal(
            """{"type":"number","minimum":1.5,"exclusiveMinimum":true,"maximum":2.5,"exclusiveMaximum":true}""",
            older);
        Assert.Equal("""{"type":"number","exclusiveMinimum":1.5,"exclusiveMaximum":2.5}""", newer);
    }
}
