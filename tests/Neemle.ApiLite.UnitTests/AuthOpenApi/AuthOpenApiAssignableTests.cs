using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiAssignableTests
{
    private const string Types = """
        namespace G
        {
            public class Base
            {
                public virtual string Over { get; set; } = "";
                public string BaseOnly { get; set; } = "";
            }
            public class Body : Base
            {
                public string Name { get; set; } = "";
                public string Computed => Name + "!";
                public string Init { get; init; } = "";
                public string Closed { get; private set; } = "";
                public string Guarded { get; protected set; } = "";
                [JsonInclude] public string Included { get; internal set; } = "";
                public override string Over => base.Over;
                public int[] Tags { get; } = [];
            }
            public class Constructed
            {
                public Constructed(string label, int count) { Label = label; Count = count; }
                public string Label { get; }
                public int Count { get; }
                public string Note => Label + Count;
            }
            public class Unbound
            {
                static Unbound() { }
                private Unbound(int weight) { Weight = weight; }
                public Unbound(long weight) { Weight = (int)weight; }
                public int Weight { get; }
                public string Name { get; set; } = "";
            }
            [ApiController("")]
            public class C
            {
                [Post("b")] public Task<IResult> B(Body body) => Task.FromResult(Results.Text(string.Join("|", new[]
                {
                    "Name=" + body.Name, "Init=" + body.Init, "Closed=" + body.Closed, "Guarded=" + body.Guarded,
                    "Included=" + body.Included, "Over=" + body.Over, "BaseOnly=" + body.BaseOnly,
                    "Tags=" + body.Tags.Length, "Computed=" + body.Computed,
                })));
                [Post("c")] public Task<IResult> K(Constructed body) =>
                    Task.FromResult(Results.Text(string.Join("|", new[]
                    {
                        "Label=" + body.Label, "Count=" + body.Count, "Note=" + body.Note,
                    })));
                [Post("u")] public Task<IResult> U(Unbound body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private const string Context = """
        namespace G
        {
            [JsonSerializable(typeof(Body))] [JsonSerializable(typeof(Constructed))]
            [JsonSerializable(typeof(Unbound))]
            public partial class Wire : JsonSerializerContext { }
        }
        """;

    private static readonly Lazy<Assembly> JsonLite = new(() => AuthOpenApiRuntime.Build(Types));
    private static readonly Lazy<Assembly> SystemTextJson = new(() => AuthOpenApiRuntime.Build(Types + Context, true));

    private static Assembly Of(bool stj) => stj ? SystemTextJson.Value : JsonLite.Value;

    private static string[] Documented(Assembly assembly, string schema)
    {
        var document = SecOpenApi.Document(assembly);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(document);
        return [.. parsed.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schema)
            .GetProperty("properties").EnumerateObject().Select(p => p.Name)];
    }

    private static string Posted(bool stj, params string[] members)
    {
        string Name(string member) => stj ? member : char.ToLowerInvariant(member[0]) + member[1..];
        return "{" + string.Join(",", members.Select(m => "\"" + Name(m) + "\":\"v-" + m + "\"")) + "}";
    }

    private static async Task<string[]> Read(bool stj, string route, string body)
    {
        var answer = await AuthOpenApiRuntime.Call(Of(stj), route, "POST", body);
        Assert.Equal(200, answer.Status);
        return [.. answer.Text.Split('|').Where(p => p.EndsWith("=v-" + p[..p.IndexOf('=')], StringComparison.Ordinal))
            .Select(p => p[..p.IndexOf('=')]).Order()];
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] a body member is documented exactly when the server assigns what is "
                          + "sent in it: a get-only property, a private or protected setter and a computed member are "
                          + "not request members")]
    [InlineData(false, "BaseOnly,Init,Name,Over")]
    [InlineData(true, "BaseOnly,Included,Init,Name")]
    public async Task A_member_is_documented_when_it_is_read(bool stj, string expected)
    {
        var every = new[] { "Name", "Computed", "Init", "Closed", "Guarded", "Included", "Over", "BaseOnly", "Tags" };
        var read = await Read(stj, "b", Posted(stj, every.Where(m => m != "Tags").ToArray()));
        string Cased(string m) => stj ? m : char.ToLowerInvariant(m[0]) + m[1..];

        Assert.Equal(expected.Split(','), read);
        Assert.Equal(read.Select(Cased).Order(), Documented(Of(stj), "Body").Order());
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] a get-only property that a public constructor parameter of the same "
                          + "name and type binds is a request member")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_constructor_bound_member_is_documented(bool stj)
    {
        string Cased(string m) => stj ? m : char.ToLowerInvariant(m[0]) + m[1..];
        var answer = await AuthOpenApiRuntime.Call(
            Of(stj), "c", "POST", "{\"" + Cased("Label") + "\":\"v-Label\",\"" + Cased("Count") + "\":3,\""
            + Cased("Note") + "\":\"v-Note\"}");

        Assert.Equal((200, "Label=v-Label|Count=3|Note=v-Label3"), answer);
        Assert.Equal([Cased("Count"), Cased("Label")], Documented(Of(stj), "Constructed").Order().ToArray());
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] a get-only property is no request member when the only public "
                          + "constructor parameter of its name has another type, or the constructor is not public")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_constructor_that_does_not_bind_documents_nothing(bool stj)
    {
        string Cased(string m) => stj ? m : char.ToLowerInvariant(m[0]) + m[1..];

        Assert.Equal([Cased("Name")], Documented(Of(stj), "Unbound"));
    }
}
