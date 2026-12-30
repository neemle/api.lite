using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodyBoundTests
{
    private const string Action = "[ApiController(\"\")] public class C { [Post(\"x\")] public Task<IResult> A(";

    private static string Source(string types, string body) => "namespace B { " + Published(types) + " " + Action + body
        + " body) => Task.FromResult(Results.Ok()); } }";

    // A public action takes only public types.
    private static string Published(string types) =>
        System.Text.RegularExpressions.Regex.Replace(types, @"(?<!public )\b(record|class) ", "public $1 ");

    private static async Task<(GeneratorCompileHarness.Outcome Run, long Milliseconds)> Finished(
        string source, params MetadataReference[] references) => await Finished(source, false, references);

    private static async Task<(GeneratorCompileHarness.Outcome Run, long Milliseconds)> Finished(
        string source, bool stj, MetadataReference[] references)
    {
        var watch = Stopwatch.StartNew();
        var task = Task.Run(() => AuthOpenApiRuntime.Generate(source, stj, references: references));
        var done = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30))) == task;
        Assert.True(done, "the generators did not finish in 30 seconds");
        return (await task, watch.ElapsedMilliseconds);
    }

    private static string[] NoEnd(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Where(d => d.Id == "APILITE066").Select(d => d.GetMessage())];

    [Theory(DisplayName = "[UC-030] [APIL-131] a REST body whose type expands without end fails the build with one "
                          + "diagnostic that names the member, the type and the remedy, in seconds")]
    [InlineData("record Node<T>(Node<List<T>> Next);", "Node<int>", "B.Node<T>", "Node.next", "levels deep")]
    [InlineData("record Pair<T>(Pair<Pair<T>> Next);", "Pair<int>", "B.Pair<T>", "Pair.next", "levels deep")]
    [InlineData("class Cn<T> { public Cn<Cn<T>>? Next { get; set; } }", "Cn<int>", "B.Cn<T>", "Cn.next", "levels deep")]
    [InlineData("record Two<T>(Two<List<T>> A, Two<T[]> B);", "Two<int>", "B.Two<T>", "Two.", "distinct types")]
    [InlineData(
        "class Wide<T> { public Wide<Wide<T>>? A { get; set; } public Wide<List<T>>? B { get; set; } }",
        "Wide<int>", "B.Wide<T>", "Wide.", "distinct types")]
    public async Task A_body_with_no_end_is_refused(string types, string body, string type, string member, string cause)
    {
        var (run, _) = await Finished(Source(types, body));

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'B.C.A(body)'", message);
        Assert.Contains("'" + type + "'", message);
        Assert.Contains("through '" + member, message);
        Assert.Contains(cause, message);
        Assert.Contains("itself with a deeper type argument at each step", message);
        Assert.DoesNotContain("declared in assembly", message);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] under System.Text.Json the same bodies are refused too, in seconds: "
                          + "the walk is ours and does not wait for the codec")]
    [InlineData("record Node<T>(Node<List<T>> Next);", "Node<int>", "B.Node<T>", "levels deep")]
    [InlineData("record Two<T>(Two<List<T>> A, Two<T[]> B);", "Two<int>", "B.Two<T>", "distinct types")]
    public async Task A_body_with_no_end_is_refused_under_stj(string types, string body, string type, string cause)
    {
        var (run, _) = await Finished(Source(types, body), true, []);

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'B.C.A(body)'", message);
        Assert.Contains("'" + type + "'", message);
        Assert.Contains(cause, message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131] a base type that holds the derived type with its own argument ends: "
                        + "the body is described and nothing is reported")]
    public async Task A_derived_type_in_its_base_ends()
    {
        var types = "class Base<T> { public T? Self { get; set; } public List<T>? Many { get; set; } } "
            + "class Tree<T> : Base<Tree<T>> { }";

        var (run, _) = await Finished(Source(types, "Tree<int>"));

        Assert.Empty(NoEnd(run));
    }

    private static string Chain(int length, string tail = "")
    {
        var types = Enumerable.Range(1, length).Select(i => "public class R" + i + " { public string V { get; set; } "
            + (i < length ? "public R" + (i + 1) + " Next { get; set; } " : tail) + "}");
        return string.Join(" ", types);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] 63 and 64 levels of distinct records are described; the 65th and "
                          + "the 70th are reported")]
    [InlineData(1, false)]
    [InlineData(63, false)]
    [InlineData(64, false)]
    [InlineData(65, true)]
    [InlineData(70, true)]
    public async Task The_depth_bound_is_64_levels(int length, bool refused)
    {
        var (run, _) = await Finished(Source(Chain(length), "R1"));

        Assert.Equal(refused ? 1 : 0, NoEnd(run).Length);
        if (refused) Assert.Contains("'B.R65'", NoEnd(run)[0]);
        if (refused) Assert.Contains("describes the body down to that depth and cuts it there", NoEnd(run)[0]);
        if (refused) Assert.Contains("a chain of distinct types is finite", NoEnd(run)[0]);
        if (refused) Assert.DoesNotContain("no end", NoEnd(run)[0]);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var document = SecOpenApi.Document(assembly);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        Assert.Contains("\"R" + Math.Min(length, 64) + "\":{", document);
        Assert.DoesNotContain("\"R65\":{", document);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 L2] a chain of 64 records that ends in a type json.lite has not met "
                          + "is described by the document and refused by json.lite, and builds under stj")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_chain_of_64_is_described_and_json_lite_has_its_own_limit(bool stj)
    {
        var types = string.Join(" ", Enumerable.Range(1, 64).Select(i => "public class R" + i + " { public "
            + (i < 64 ? "R" + (i + 1) : "string") + "? Next { get; set; } }"));

        var (run, _) = await Finished(Source(types, "R1"), stj, []);

        Assert.Empty(NoEnd(run));
        Assert.Contains("R64", run.Text("ApiLite.OpenApi.g.cs"));
        var refusal = run.Diagnostics.Where(d => d.Id == "JSONLITE001").Select(d => d.GetMessage()).ToArray();
        Assert.Equal(!stj, refusal.Length > 0);
        if (!stj) Assert.Contains("nested more than 64 types deep", refusal[0]);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D1] a [McpConfiguredMap] container is refused at every level the body "
                          + "walk describes, 63 levels below the body included, and the 64th level is APILITE066's, "
                          + "under both codecs")]
    [InlineData(1, true, false)]
    [InlineData(32, true, false)]
    [InlineData(40, true, false)]
    [InlineData(63, true, false)]
    [InlineData(64, false, false)]
    [InlineData(1, true, true)]
    [InlineData(32, true, true)]
    [InlineData(40, true, true)]
    [InlineData(63, true, true)]
    [InlineData(64, false, true)]
    public async Task A_marker_is_refused_as_deep_as_the_walk_describes(int depth, bool refused, bool stj)
    {
        var types = string.Join(" ", Enumerable.Range(0, depth + 1).Select(i => "public class M" + i + " { "
            + (i < depth ? "public M" + (i + 1) + "? Next { get; set; }"
                : "[McpConfiguredMap] public Dictionary<string, string>? Bag { get; set; }") + " }"));

        var (run, _) = await Finished(Source(types, "M0"), stj, []);

        Assert.Equal(refused, run.Diagnostics.Any(d => d.Id == "APILITE017"));
        Assert.Equal(!refused, NoEnd(run).Length == 1);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] what the 64th record reaches decides: a 65th record, an array, a "
                          + "dictionary or a list of it is reported; a type it already described and a framework "
                          + "type are not")]
    [InlineData("public R65 Deeper { get; set; }", true)]
    [InlineData("public R65[] Deeper { get; set; }", true)]
    [InlineData("public R65[][] Deeper { get; set; }", true)]
    [InlineData("public Dictionary<string, R65> Deeper { get; set; }", true)]
    [InlineData("public List<R65> Deeper { get; set; }", true)]
    [InlineData("public R1 Back { get; set; }", false)]
    [InlineData("public System.Version Seen { get; set; }", false)]
    public async Task What_the_last_record_reaches_decides(string tail, bool refused)
    {
        var types = Chain(64, tail) + " public class R65 { public string V { get; set; } }";
        var (run, _) = await Finished(Source(types, "R1"));

        var messages = NoEnd(run);
        Assert.Equal(refused ? 1 : 0, messages.Length);
        if (refused) Assert.Contains("reaches 'B.R65' through 'R64.deeper'", messages[0]);
        if (refused) Assert.DoesNotContain("declared in assembly", messages[0]);
        var document = SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] a list nested past the bound is reported with the nesting remedy and "
                        + "no assembly to blame: the type that holds it is the framework's")]
    public async Task A_framework_list_nested_past_the_bound_names_no_assembly()
    {
        var body = string.Concat(Enumerable.Repeat("List<", 66)) + "string"
            + string.Concat(Enumerable.Repeat(">", 66));

        var (run, _) = await Finished(Source("", body));

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("more than 64 levels deep", message);
        Assert.Contains("itself with a deeper type argument at each step", message);
        Assert.DoesNotContain("declared in assembly", message);
    }

    private const string Shop = "namespace Shop { public record Node<T>(Node<List<T>> Next); "
        + "public record Order(string Number); }";

    [Fact(DisplayName = "[UC-030] [APIL-131] a body type of a referenced assembly that has no end names the "
                        + "assembly and a remedy the host can take")]
    public async Task A_referenced_body_names_its_assembly()
    {
        var (run, _) = await Finished(
            "namespace B { " + Action + "Shop.Node<int> body) => Task.FromResult(Results.Ok()); } }",
            AuthOpenApiRuntime.Library(Shop));

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'Node' is declared in assembly ShopLib", message);
        Assert.Contains("take a body type of your own in this action and map it to that type", message);
        Assert.Contains("or ask the owner of that assembly to remove the nesting", message);
        Assert.DoesNotContain("narrow that type", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131] the advised remedy builds: an action with a body type of its own and no "
                        + "diagnostic")]
    public async Task The_advised_remedy_builds()
    {
        var host = "namespace B { public record Mine(string Number); " + Action
            + "Mine body) => Task.FromResult(Results.Text(new Shop.Order(body.Number).Number)); } }";

        var (run, _) = await Finished(host, AuthOpenApiRuntime.Library(Shop));

        Assert.Empty(NoEnd(run));
        Assert.Equal("", AuthOpenApiRuntime.Errors(run));
        GeneratorCompileHarness.EmitAndLoad(run);
    }
}
