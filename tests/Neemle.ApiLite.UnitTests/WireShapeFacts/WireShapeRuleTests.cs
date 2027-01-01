using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeRuleTests
{
    private const string Types = """
        public sealed class Line { [MaxLength(4)] public string? Code { get; set; } }
        public sealed class Loose { [Maximum(3)] public int N { get; set; } }
        public sealed class Draft
        {
            [Required, Email] public string Mail { get; set; } = "";
            [MinLength(2), MaxLength(8), Pattern("^x")] public string Code { get; set; } = "";
            [OneOf("a", "b")] public string? Kind { get; set; }
            [Url] public string? Link { get; set; }
            [Minimum(1), Maximum(9)] public int Rank { get; set; }
            [Valid, MinItems(1), MaxItems(2)] public List<Line>? Lines { get; set; }
            public Loose? Loose { get; set; }
            [McpConfiguredMap] public ConfiguredFieldMap? Fields { get; set; }
        }
        public class Named { [MinLength(2)] public virtual string Name { get; set; } = ""; }
        public sealed class Renamed : Named { [MinLength(3)] public override string Name { get; set; } = ""; }
        public sealed class Capped { [Maximum(9, Exclusive = true)] public int Below { get; set; } }
        public sealed class Plain { public Line? Part { get; set; } }
        """;

    private const string Actions = """
        [Post("draft")] public Task<Outcome<Draft>> Save(Draft body) => null!;
        [Post("renamed")] public Task<Outcome<Renamed>> Rename(Renamed body) => null!;
        [Post("capped")] public Task<Outcome<Capped>> Cap(Capped body) => null!;
        [Post("lines")] public Task<IResult> Lines(List<Line> body) => null!;
        [Post("plain")] public Task<IResult> Under(Plain body) => null!;
        [Post("array")] public Task<IResult> Arrayed(Line[] body) => null!;
        [Post("many")] public Task<IResult> Many(List<Draft> body) => null!;
        """;

    private static readonly (string, string) Publishing = ("ApiLitePublishValidation", "true");

    private static IEnumerable<string> Spelt(WireShape.Member member) =>
        member.Rules.Select(rule => member.Name + "." + rule.Keyword + "=" + rule.Value);

    private static IEnumerable<string> Spelt(IEnumerable<WireShape.Message> messages, string name) =>
        WireFactsFixture.Single(messages, name).Members.SelectMany(Spelt);

    [Fact(DisplayName = "[APIL-268] AC3 each request member carries the rules REST publishes, nested members and list "
        + "elements included, and a result carries none")]
    public void Every_published_rule_is_carried()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save", Publishing);

        Assert.Equal(
            [
                "mail.format=\"email\"", "code.minLength=2", "code.maxLength=8", "code.pattern=\"^x\"",
                "kind.enum=[\"a\",\"b\"]", "link.format=\"uri\"", "rank.minimum=1", "rank.maximum=9",
                "lines.minItems=1", "lines.maxItems=2",
            ],
            Spelt(shape.Requests, "Draft"));
        Assert.Equal(["code.maxLength=4"], Spelt(shape.Requests, "Line"));
        Assert.Empty(Spelt(shape.Requests, "Loose"));
        Assert.All(shape.Results.SelectMany(message => message.Members), member =>
        {
            Assert.Empty(member.Rules);
            Assert.False(member.Required);
        });
    }

    [Fact(DisplayName = "[APIL-268] AC3 the keywords REST publishes only when told to are left out otherwise")]
    public void The_gated_keywords_follow_the_build_property()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save");

        Assert.Equal(
            [
                "code.maxLength=1000", "code.pattern=\"^x\"", "kind.enum=[\"a\",\"b\"]", "link.format=\"uri\"",
                "rank.minimum=1", "rank.maximum=9", "lines.minItems=1", "lines.maxItems=2",
            ],
            Spelt(shape.Requests, "Draft"));
        Assert.Empty(Spelt(shape.Requests, "Line"));
    }

    [Fact(DisplayName = "[APIL-268] AC3 a request member is required where the OpenAPI document requires it")]
    public void Required_members_are_marked()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save");

        Assert.Equal(
            ["mail", "rank"],
            WireFactsFixture.Single(shape.Requests, "Draft").Members.Where(m => m.Required).Select(m => m.Name));
    }

    [Fact(DisplayName = "[APIL-268] AC3 a rule restated on an override is listed with the one it restates, and an "
        + "exclusive bound is one keyword with the number")]
    public void Restated_and_exclusive_rules()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        var renamed = WireShapeFixture.Read(compilation, "Rename", Publishing);
        var capped = WireShapeFixture.Read(compilation, "Cap");

        Assert.Equal(["name.minLength=3", "name.minLength=2"], Spelt(renamed.Requests, "Renamed"));
        Assert.Equal(["below.exclusiveMaximum=9"], Spelt(capped.Requests, "Capped"));
    }

    [Theory(DisplayName = "[APIL-268] AC3 a type reached by a way REST does not check states no rules")]
    [InlineData("Lines")]
    [InlineData("Under")]
    [InlineData("Arrayed")]
    public void An_unchecked_type_is_silent(string action)
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), action, Publishing);

        Assert.Empty(Spelt(shape.Requests, "Line"));
    }

    [Theory(DisplayName = "[APIL-268] AC3 the rules and the required members of a body are those of its OpenAPI "
        + "document")]
    [InlineData("Save", "true")]
    [InlineData("Save", "false")]
    [InlineData("Rename", "true")]
    [InlineData("Lines", "true")]
    [InlineData("Under", "true")]
    public void The_rules_agree_with_the_document(string action, string publish)
    {
        var only = Actions.Split('\n').Single(line => line.Contains(" " + action + "(", StringComparison.Ordinal));
        var compilation = WireFactsFixture.Compile(Types, only, platform: true);
        using var schemas = Schemas(compilation, publish);

        var shape = WireShapeFixture.Read(
            compilation, action, ("ApiLitePublishValidation", publish));

        Assert.NotEmpty(shape.Requests);
        foreach (var message in shape.Requests)
        {
            var schema = schemas.RootElement.GetProperty(message.Name);
            Assert.Equal(Published(schema), message.Members.SelectMany(Spelt).Order(StringComparer.Ordinal));
            var required = schema.TryGetProperty("required", out var names)
                ? names.EnumerateArray().Select(name => name.GetString()!).ToArray()
                : [];
            Assert.Equal(required, message.Members.Where(m => m.Required).Select(m => m.Name));
        }
    }

    [Fact(DisplayName = "[APIL-268] AC3 merged by id, none where one action's shape carries none, the rules of "
        + "several actions are those of their one OpenAPI document")]
    public void The_rules_of_several_actions_merge_into_the_document()
    {
        var both = string.Join('\n', Actions.Split('\n').Where(line =>
            line.Contains(" Save(", StringComparison.Ordinal) || line.Contains(" Many(", StringComparison.Ordinal)));
        var compilation = WireFactsFixture.Compile(Types, both, platform: true);
        using var schemas = Schemas(compilation, "true");
        var shapes = new[] { "Save", "Many" }
            .Select(action => WireShapeFixture.Read(compilation, action, Publishing)).ToArray();

        var alone = Spelt(shapes[0].Requests, "Draft");
        var merged = shapes.SelectMany(shape => shape.Requests).GroupBy(message => message.Id).ToArray();

        Assert.NotEmpty(alone);
        foreach (var group in merged)
        {
            var carried = group
                .Select(message => message.Members.SelectMany(Spelt).Order(StringComparer.Ordinal).ToArray())
                .OrderBy(rules => rules.Length).First();
            Assert.Equal(Published(schemas.RootElement.GetProperty(group.First().Name)), carried);
        }
    }

    private static JsonDocument Schemas(CSharpCompilation compilation, string publish)
    {
        var properties = new BuildProperties(
            new Dictionary<string, string> { ["build_property.ApiLitePublishValidation"] = publish });
        var run = GeneratorCompileHarness.Run(compilation, properties, new OpenApiGenerator());
        var constant = (string)GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(type => type.Name.EndsWith("OpenApi", StringComparison.Ordinal))
            .GetField("Schemas")!.GetRawConstantValue()!;
        return JsonDocument.Parse("{" + constant + "}");
    }

    [Fact(DisplayName = "[APIL-268] AC5 two reads with their facts are equal values, and a changed rule is "
        + "another one")]
    public void The_facts_are_values()
    {
        var first = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save", Publishing);
        var second = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Save", Publishing);
        var changed = WireShapeFixture.Read(
            WireFactsFixture.Compile(
                Types.Replace("MaxLength(4)", "MaxLength(5)", StringComparison.Ordinal), Actions),
            "Save", Publishing);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, changed);
    }

    // The keywords the rules add to the properties of one component, without those that say the type.
    private static IEnumerable<string> Published(JsonElement schema)
    {
        string[] shaping = ["type", "items", "$ref", "additionalProperties", "description"];
        var keywords = new List<string>();
        foreach (var property in schema.GetProperty("properties").EnumerateObject())
        foreach (var member in property.Value.EnumerateObject().Where(member => !shaping.Contains(member.Name)))
        {
            var stated = member.Name == "allOf"
                ? member.Value.EnumerateArray().SelectMany(further => further.EnumerateObject())
                : [member];
            keywords.AddRange(stated.Select(k => property.Name + "." + k.Name + "=" + k.Value.GetRawText()));
        }

        return keywords.Order(StringComparer.Ordinal);
    }
}
