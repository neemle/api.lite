using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-271 QA (throwaway). Body shapes, their inputs and REST's answers. Compiles at base and at head.
internal static class QaBodies
{
    internal sealed record Shape(string Name, string Type, string Declarations, string[] Seeds);

    private const string Line = "public sealed class Line { public required string Sku { get; set; } public int Qty { get; set; } }";

    internal static readonly Shape[] Shapes =
    [
        new("item", "Item",
            """
            public enum Tone { Low, High }
            public sealed class Ruled { [MaxLength(4)] public required string Sku { get; set; } public int Qty { get; set; } }
            public sealed class Item
            {
                [Required, MaxLength(3)] public string? Name { get; set; }
                public required int Count { get; set; }
                [Check(nameof(Even))] public int Step { get; set; }
                public Tone Tone { get; set; }
                [Valid] public List<Ruled> Lines { get; set; } = new();
                [McpConfiguredMap] public Dictionary<string, object?>? Bag { get; set; }
                [McpConfiguredMap(AllowsObjectValues = true)] public Dictionary<string, object?>? More { get; set; }
                public static bool Even(int value) => value % 2 == 0;
            }
            """,
            ["""{"name":"ab","count":1,"step":2,"tone":1,"lines":[{"sku":"s","qty":1}],"bag":{"a":"x","b":2},"more":{"k":{"z":1}}}""",
             """{"name":"abcd","step":1,"bag":{"a":[1]},"more":{"a":[1]},"lines":[null,{}]}"""]),
        new("bare", "Bare",
            """
            public sealed class Bare
            {
                public required string Title { get; set; }
                public string Note { get; set; } = "";
                public List<Line> Lines { get; set; } = new();
                public Dictionary<string, Line> Named { get; set; } = new();
                public List<List<Line>> Grid { get; set; } = new();
            }
            """,
            ["""{"title":"t","note":"n","lines":[{"sku":"a"}],"named":{"k":{"sku":"b"}},"grid":[[{"sku":"c"}]]}"""]),
        new("record", "Rec", """public sealed record Rec(string A, int B = 5, string? C = null, Line? D = null);""",
            ["""{"a":"x","b":2,"c":"y","d":{"sku":"s"}}"""]),
        new("renamed", "Renamed",
            """
            public sealed class Renamed
            {
                [System.Text.Json.Serialization.JsonPropertyName("x_y")] public required string Xy { get; set; }
                [System.Text.Json.Serialization.JsonIgnore] public int Hidden { get; set; }
                public required int MaxValue { get; set; }
                public string URL { get; set; } = "";
            }
            """,
            ["""{"x_y":"a","maxValue":1,"url":"u"}"""]),
        new("derived", "Child",
            """
            public class Parent { [Required] public string? Id { get; set; } public required int Rank { get; set; } }
            public sealed class Child : Parent { [MinLength(2)] public string Tag { get; set; } = "aa"; }
            """,
            ["""{"id":"i","rank":1,"tag":"ab"}"""]),
        new("scalars", "Scalars",
            """
            [System.Flags] public enum Bits { None = 0, A = 1, B = 2 }
            public sealed class Scalars
            {
                public long L { get; set; }
                public decimal M { get; set; }
                public double F { get; set; }
                public Guid G { get; set; }
                public DateTime T { get; set; }
                public DateTimeOffset O { get; set; }
                public DateOnly D { get; set; }
                public TimeSpan S { get; set; }
                public byte[] Raw { get; set; } = Array.Empty<byte>();
                public char Ch { get; set; }
                public Uri? U { get; set; }
                public Bits Flags { get; set; }
                public bool? Maybe { get; set; }
            }
            """,
            ["""{"l":1,"m":1.5,"f":2.5,"g":"00000000-0000-0000-0000-000000000001","t":"2027-01-01T00:00:00Z","o":"2027-01-01T00:00:00+01:00","d":"2027-01-01","s":"01:00:00","raw":"AQID","ch":"c","u":"http://a.test/","flags":3,"maybe":true}"""]),
        new("litescalars", "Numbers",
            """
            [System.Flags] public enum Marks { None = 0, A = 1, B = 2 }
            public sealed class Numbers
            {
                public long L { get; set; }
                public ulong UL { get; set; }
                public decimal M { get; set; }
                public double F { get; set; }
                public float Fl { get; set; }
                public byte By { get; set; }
                public Guid G { get; set; }
                public DateTime T { get; set; }
                public DateTimeOffset O { get; set; }
                public Marks Flags { get; set; }
                public bool? Maybe { get; set; }
                public int? Opt { get; set; }
            }
            """,
            ["""{"l":1,"ul":2,"m":1.5,"f":2.5,"fl":1.5,"by":9,"g":"00000000-0000-0000-0000-000000000001","t":"2027-01-01T00:00:00Z","o":"2027-01-01T00:00:00+01:00","flags":3,"maybe":true,"opt":4}"""]),
        new("three", "Three",
            """
            public sealed class Three
            {
                public Optional<string> Title { get; set; }
                public Optional<int?> Rank { get; set; }
                public Clearable<int>? Size { get; set; }
                public StrictNumeric<decimal>? Price { get; set; }
                public string? Note { get; set; } = "dflt";
            }
            """,
            ["""{"title":"t","rank":1,"size":2,"price":3.5,"note":"n"}"""]),
        new("fields", "Fields",
            """
            public sealed class Fields
            {
                [McpConfiguredMap] public ConfiguredFieldMap? Values { get; set; }
                [Required] public string? Name { get; set; }
            }
            """,
            ["""{"values":{"a":1,"b":"x","c":["y"]},"name":"n"}"""]),
        new("jsonish", "Jsonish",
            """public sealed class Jsonish { public System.Text.Json.JsonElement Doc { get; set; } public object? Any { get; set; } public required string K { get; set; } }""",
            ["""{"doc":{"a":[1,"b"]},"any":{"c":1},"k":"v"}"""]),
        new("ruledstruct", "Point", """public struct Point { [Minimum(1)] public int X { get; set; } [McpConfiguredMap] public Dictionary<string, object?>? Bag { get; set; } }""",
            ["""{"x":3,"bag":{"a":1}}"""]),
        new("maybestruct", "Spot?", """public struct Spot { public required int Y { get; set; } [Maximum(9)] public int Z { get; set; } }""",
            ["""{"y":1,"z":2}"""]),
        new("rules", "Rules",
            """
            public sealed class Ruled { [MaxLength(4)] public required string Sku { get; set; } public int Qty { get; set; } }
            public sealed class Rules
            {
                [Pattern("^[a-z]+$")] public string? Code { get; set; }
                [Email] public string? Mail { get; set; }
                [Url] public string? Site { get; set; }
                [OneOf("a", "b")] public string? Pick { get; set; }
                [MinItems(1), MaxItems(2)] public List<string>? Tags { get; set; }
                [Minimum(1), Maximum(5)] public int N { get; set; }
                [Valid] public Ruled? One { get; set; }
                [Valid] public Dictionary<string, Ruled>? Many { get; set; }
            }
            """,
            ["""{"code":"ab","mail":"a@b.co","site":"http://a.test","pick":"a","tags":["x"],"n":2,"one":{"sku":"s"},"many":{"k":{"sku":"t"}}}"""]),
        new("list", "List<Line>", "", ["""[{"sku":"a","qty":1},{"sku":"b"}]"""]),
        new("array", "Line[]", "", ["""[{"sku":"a"}]"""]),
        new("map", "Dictionary<string, Line>", "", ["""{"k":{"sku":"a"},"l":{"sku":"b"}}"""]),
        new("nested", "List<Dictionary<string, List<Line>>>", "", ["""[{"k":[{"sku":"a"}]}]"""]),
        new("ints", "List<int>", "", ["[1,2]"]),
        new("strings", "string[]", "", ["[\"a\"]"]),
        new("element", "System.Text.Json.JsonElement", "", ["""{"a":1}"""]),
        new("enum", "Color", "public enum Color { Red, Green }", ["1", "\"Green\""]),
        new("plain", "Plain", "public sealed class Plain { public string? Text { get; set; } }", ["""{"text":"a"}"""]),
    ];

    private const string Usings = """
        #nullable enable
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Linq;
        using System.Text;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Fx;

        """;

    private const string Show = """
        public static class Show
        {
            public static Task<IResult> As(object? value)
            {
                var text = new StringBuilder();
                Write(text, value, 0);
                return Task.FromResult(Results.Text(text.ToString(), "text/plain"));
            }

            private static void Write(StringBuilder into, object? value, int depth)
            {
                if (value is null) { into.Append("null"); return; }
                if (depth > 8) { into.Append("deep"); return; }
                if (value is string s) { into.Append('"').Append(s).Append('"'); return; }
                if (value is JsonElement e) { into.Append("el:").Append(e.ValueKind == JsonValueKind.Undefined ? "undef" : e.GetRawText()); return; }
                if (value is DateTime dt) { into.Append(dt.ToString("O", CultureInfo.InvariantCulture)).Append(dt.Kind); return; }
                if (value is DateTimeOffset dto) { into.Append(dto.ToString("O", CultureInfo.InvariantCulture)); return; }
                var type = value.GetType();
                into.Append(type.Name).Append(':');
                if (type.IsPrimitive || type.IsEnum || value is decimal or Guid or TimeSpan or DateOnly or Uri)
                {
                    into.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
                }
                if (value is IEnumerable many)
                {
                    into.Append('[');
                    foreach (var item in many) { Write(into, item, depth + 1); into.Append(','); }
                    into.Append(']');
                    return;
                }
                into.Append('{');
                foreach (var property in type.GetProperties().Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name))
                {
                    into.Append(property.Name).Append('=');
                    try { Write(into, property.GetValue(value), depth + 1); }
                    catch (Exception failure) { into.Append("!").Append(failure.GetType().Name); }
                    into.Append(';');
                }
                into.Append('}');
            }
        }

        """;

    private static string Source(Shape shape) =>
        Usings + Line + "\n" + shape.Declarations + "\n" + Show
        + "[ApiController]\npublic sealed class Bodies { [Post(\"b\")] public Task<IResult> Take("
        + shape.Type + " body) => Show.As(body); }\n";

    private static string Context(string bodyTypeName, string typeFull) => Usings + $$"""
        [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
        public sealed class Ctx : JsonSerializerContext
        {
            private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            };

            public Ctx() : base(null) { }
            public static Ctx Default { get; } = new();
            protected override JsonSerializerOptions? GeneratedSerializerOptions => Web;
            public override JsonTypeInfo? GetTypeInfo(Type type) => Web.GetTypeInfo(type);
            public JsonTypeInfo<{{typeFull}}> {{bodyTypeName}} => (JsonTypeInfo<{{typeFull}}>)Web.GetTypeInfo(typeof({{typeFull}}));
        }
        """;

    internal sealed record Built(Assembly Assembly, RouteEndpoint Endpoint, ServiceProvider Services);

    internal delegate IEnumerable<string> Extra(ApiGenerator.Controller controller, string? json, ApiLiteBindings bindings);

    internal static Built Build(Shape shape, bool list, bool stj, Extra? extra)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteValidationErrors"] = list ? "list" : "first",
        };
        if (stj) values["build_property.ApiLiteJson"] = "stj";
        var properties = new BuildProperties(values);
        var bindings = ApiLiteBindings.From(properties.GlobalOptions);

        var assemblyName = "QaBody_" + Guid.NewGuid().ToString("N");
        var source = Source(shape);
        var first = GeneratorCompileHarness.Compile(
            assemblyName, [GeneratorCompileHarness.Parse(source)], GeneratedFixture.HostReferences());
        var wire = OpenApiWireSettings.From(properties.GlobalOptions).In(first);
        var controller = ApiGenerator.ReadController(
            first.GetTypeByMetadataName("Fx.Bodies")!, ModelDeclarations.Empty, wire, list);
        var parameter = controller.Actions.Single().Params.Single();

        var trees = new List<SyntaxTree> { GeneratorCompileHarness.Parse(source) };
        if (stj) trees.Add(GeneratorCompileHarness.Parse(Context(parameter.BodyTypeName!, parameter.TypeFull)));
        var compilation = GeneratorCompileHarness.Compile(assemblyName, trees, GeneratedFixture.HostReferences());
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var output = run.Output;
        if (extra is not null)
        {
            var json = bindings.UsesJsonLite ? null : ApiGenerator.FindJsonContext(run.Output);
            output = output.AddSyntaxTrees(
                extra(controller, json, bindings).Select(m => GeneratorCompileHarness.Parse(m)).ToArray());
        }

        var assembly = GeneratedFixture.Load(run with { Output = output });
        var endpoint = EndpointRuntimeHarness.Endpoints(
            assembly, EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider()).Single();
        return new Built(assembly, endpoint, EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider());
    }

    internal static string Stable(string text) => Regex.Replace(text, "[0-9a-f]{32}", "G");

    internal static async Task<string> OverRest(Built built, byte[] body, string? contentType)
    {
        try
        {
            var captured = await EndpointRuntimeHarness.InvokeAsync(
                built.Endpoint, built.Services, new Dictionary<string, string>(), ctx =>
                {
                    ctx.Request.Method = "POST";
                    ctx.Request.ContentType = contentType;
                    ctx.Request.Body = new MemoryStream(body);
                });
            if (captured.StatusCode == 200) return "ok:" + Stable(captured.Text);
            if (captured.StatusCode != 400) return "status " + captured.StatusCode + " " + Stable(captured.Text);
            return Refused(captured.Text);
        }
        catch (Exception failure)
        {
            return "threw:" + failure.GetType().Name;
        }
    }

    internal static string Refused(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("errors", out var errors)) return "error:" + Stable(root.GetProperty("error").GetString()!);
        var read = errors.EnumerateArray().Select(e => new ValidationError(
            e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!,
            e.GetProperty("message").GetString()!));
        return Entries(read, root.TryGetProperty("truncated", out var cut) && cut.GetBoolean());
    }

    internal static string Entries(IEnumerable<ValidationError> errors, bool truncated) =>
        "entries:" + string.Join(";", errors.Select(e => e.Field + "|" + e.Code + "|" + e.Message))
        + (truncated ? ";truncated" : "");

    private static readonly string[] Raw =
    [
        "null", "true", "false", "0", "1", "-1", "1.5", "7", "\"\"", "\"x\"", "\"1\"", "\"High\"", "\"abcd\"", "[]",
        "[1]", "[null]", "[{}]", "{}", "{\"a\":1}", "{\"a\":[1]}", "{\"k\":null}", "{\"k\":{}}", "1e999", "-1e999",
        "\"\\ud800\"", "99999999999999999999", "\"2027-13-01\"", "\"\\u0000\"", "{\"a\":1,\"a\":2}",
    ];

    internal static List<byte[]> Corpus(Shape shape)
    {
        var all = new List<byte[]>();
        void Text(string s) => all.Add(Encoding.UTF8.GetBytes(s));
        foreach (var fixedText in new[]
                 {
                     "", " ", "null", "{}", "[]", "1", "\"x\"", "true", "{", "[", "}", "nul", "1e999", "{\"a\":\"\\ud800\"}",
                     "{\"more\":1e999}", "{\"a\":1,\"a\":1}", "{\"A\":1,\"a\":1}", "[null]", "[{}]", "{\"k\":null}",
                 })
            Text(fixedText);
        var nulls = string.Join(",", Enumerable.Repeat("null", ValidationErrorSink.Cap + 20));
        var empties = string.Join(",", Enumerable.Repeat("{}", ValidationErrorSink.Cap + 20));
        foreach (var many in new[] { nulls, empties })
        {
            Text("[" + many + "]");
            Text("{\"title\":\"t\",\"lines\":[" + many + "]}");
            Text("{\"name\":\"abcd\",\"step\":1,\"lines\":[" + many + "]}");
            Text("[{\"k\":[" + many + "]}]");
        }

        var exactly = string.Join(",", Enumerable.Repeat("null", ValidationErrorSink.Cap));
        Text("[" + exactly + "]");
        Text("{\"title\":\"t\",\"lines\":[" + exactly + "]}");
        foreach (var depth in new[] { 62, 63, 64, 65, 200 })
        {
            var open = new string('[', depth);
            var close = new string(']', depth);
            Text(open + close);
            Text("{\"zz\":" + open + close + "}");
        }

        foreach (var seed in shape.Seeds)
        {
            var bytes = Encoding.UTF8.GetBytes(seed);
            all.Add(bytes);
            all.Add([0xEF, 0xBB, 0xBF, .. bytes]);
            all.Add([0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, .. bytes]);
            all.Add([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(seed)]);
            all.Add(Encoding.Unicode.GetBytes(seed));
            Text(seed + " ");
            Text(seed + "x");
            Text(seed + seed);
            Text(seed + ",");
            Text("/*c*/" + seed);
            Text(seed + "//c");
            if (seed.EndsWith('}') || seed.EndsWith(']')) Text(seed[..^1] + "," + seed[^1]);
            for (var cut = 1; cut < seed.Length; cut += 3) Text(seed[..cut]);
            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != (byte)'"') continue;
                if (i % 2 == 0) all.Add([.. bytes[..(i + 1)], 0xC3, 0x28, .. bytes[(i + 1)..]]);
            }

            Mutate(seed, Text);
            var random = new Random(271);
            for (var n = 0; n < 250; n++)
            {
                var copy = bytes.ToList();
                for (var k = random.Next(1, 4); k > 0 && copy.Count > 0; k--)
                {
                    var at = random.Next(copy.Count);
                    var other = (byte)"{}[]\",:0129aeEsnu\\/ *-+."[random.Next(24)];
                    switch (random.Next(3))
                    {
                        case 0: copy[at] = random.Next(4) == 0 ? (byte)random.Next(256) : other; break;
                        case 1: copy.Insert(at, other); break;
                        default: copy.RemoveAt(at); break;
                    }
                }

                all.Add([.. copy]);
            }
        }

        return all;
    }

    // Every node of the seed: replaced, removed, respelled, sent twice.
    private static void Mutate(string seed, Action<string> add)
    {
        var count = Nodes(JsonNode.Parse(seed)).Count();
        for (var index = 0; index < count; index++)
        {
            foreach (var raw in Raw)
            {
                var root = JsonNode.Parse(seed)!;
                var node = Nodes(root).ElementAt(index);
                if (node.Parent is null) continue;
                Set(node.Parent, node.Key, "__RAW__");
                add(root.ToJsonString().Replace("\"__RAW__\"", raw));
            }

            var tree = JsonNode.Parse(seed)!;
            var at = Nodes(tree).ElementAt(index);
            if (at.Parent is not JsonObject owner) continue;
            var name = (string)at.Key!;
            var value = owner[name]?.ToJsonString() ?? "null";
            foreach (var other in new[] { name.ToUpperInvariant(), char.ToUpperInvariant(name[0]) + name[1..], name + "_" })
            {
                var copy = JsonNode.Parse(seed)!;
                var target = (JsonObject)Nodes(copy).ElementAt(index).Parent!;
                var held = target[name]?.DeepClone();
                target.Remove(name);
                target["__NAME__"] = held;
                add(copy.ToJsonString().Replace("__NAME__", other));
                // The respelled member beside the original.
                target["__TWICE__"] = held?.DeepClone();
                add(copy.ToJsonString().Replace("__NAME__", name).Replace("__TWICE__", other));
            }

            owner["__DUP__"] = JsonNode.Parse(value);
            add(tree.ToJsonString().Replace("__DUP__", name));
            owner.Remove("__DUP__");
            owner.Remove(name);
            add(tree.ToJsonString());
        }
    }

    private sealed record Place(JsonNode? Parent, object? Key);

    private static void Set(JsonNode parent, object? key, string value)
    {
        if (parent is JsonObject o) o[(string)key!] = value;
        else ((JsonArray)parent)[(int)key!] = value;
    }

    private static IEnumerable<Place> Nodes(JsonNode? node, JsonNode? parent = null, object? key = null)
    {
        yield return new Place(parent, key);
        if (node is JsonObject o)
            foreach (var member in o.ToList())
                foreach (var below in Nodes(member.Value, o, member.Key)) yield return below;
        else if (node is JsonArray a)
            for (var i = 0; i < a.Count; i++)
                foreach (var below in Nodes(a[i], a, i)) yield return below;
    }
}
