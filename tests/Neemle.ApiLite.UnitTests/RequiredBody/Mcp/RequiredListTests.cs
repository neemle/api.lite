using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class RequiredListTests
{
    private const string Tools = """
        public sealed record Row(string Sku);

        public sealed record Basket(
            string Name, List<string> Tags, List<Row> Rows, List<Guid>? Ids = null, List<string> Extra = null!);

        #nullable disable
        public sealed record Loose(string Name, List<string> Tags);
        #nullable restore

        [Authorize]
        public class ListTools
        {
            [McpTool("l.take", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Take(Basket basket) => Act.Run();

            [McpTool("l.renamed", Description = "d", Mask = "Masked", Arguments = new[] { "basket.Tags = labels" }, {TOOL})]
            public Task<Outcome<Thing>> Renamed(Basket basket) => Act.Run();

            [McpTool("l.loose", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Oblivious(Loose loose) => Act.Run();
        }
        """;

    private const string Ruled = """
        public sealed record Basket([property: Neemle.ApiLite.Validation.MinLength(2)] string Name, List<string> Tags);

        [Authorize]
        public class ListTools
        {
            [McpTool("l.ruled", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Take(Basket basket) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(Source(Tools), loaded: true));

    private static string Source(string tools) =>
        ModelMcpRun.Free(tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal));

    private static ModelMcpRun.Session Start()
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        return session;
    }

    [Theory(DisplayName = "[SEC][APIL-212 AC17] a list member left out with no default, or sent as null where its type "
                          + "has none, is a validation tool error naming it, and the action does not run")]
    [InlineData("l.take", """{"name":"a"}""", "tags is required")]
    [InlineData("l.take", """{"name":"a","tags":[]}""", "rows is required")]
    [InlineData("l.take", """{"name":"a","tags":null,"rows":[]}""", "tags must not be null")]
    [InlineData("l.take", """{"name":"a","tags":[],"rows":null}""", "rows must not be null")]
    [InlineData("l.take", """{"name":"a","tags":[],"rows":[],"extra":null}""", "extra must not be null")]
    [InlineData("l.renamed", """{"name":"a","rows":[]}""", "labels is required")]
    [InlineData("l.take", """{"name":"a","tags":[],"rows":[]}""", "extra is required")]
    public void A_missing_list_is_refused(string tool, string arguments, string message)
    {
        var session = Start();

        IdentifierRefusalTests.AssertInvalid(session.Call(tool, arguments), message);
        Assert.Equal(0, session.Ran);
    }

    [Theory(DisplayName = "[APIL-212 AC17] lists that are sent, and nullable or defaulted ones left out, run the action")]
    [InlineData("""{"name":"a","tags":[],"rows":[],"extra":[]}""")]
    [InlineData("""{"name":"a","tags":"x","rows":[],"extra":[]}""")]
    [InlineData("""{"name":"a","tags":["x"],"rows":[{"sku":"s"}],"ids":null,"extra":["y"]}""")]
    public void Sent_lists_run(string arguments)
    {
        var session = Start();

        Assert.False(session.Call("l.take", arguments).IsError);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "[APIL-212 AC17] a list declared where nullability is off may be left out, as on REST")]
    public void An_oblivious_list_is_not_demanded()
    {
        var session = Start();

        Assert.False(session.Call("l.loose", """{"name":"a"}""").IsError);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "[APIL-212 AC17] the rules of the body answer before a missing list")]
    public void The_rules_answer_first()
    {
        var wrapper = ModelMcpRun.Compile(Source(Ruled)).Tools;

        var rules = wrapper.IndexOf("GeneratedValidation.Validate", StringComparison.Ordinal);
        var lists = wrapper.IndexOf("McpArgs.Unsent(__a, \"tags\")", StringComparison.Ordinal);

        Assert.True(rules >= 0 && lists > rules, wrapper);
    }

    [Theory(DisplayName = "[APIL-212 AC17] a member is told apart as left out, null or sent")]
    [InlineData("{}", "tags is required")]
    [InlineData("""{"tags":null}""", "tags must not be null")]
    [InlineData("""{"tags":[]}""", null)]
    public void The_runtime_names_what_is_unsent(string arguments, string? message)
    {
        using var document = JsonDocument.Parse(arguments);

        Assert.Equal(message, McpArgs.Unsent(document.RootElement, "tags"));
    }

    [Fact(DisplayName = "[APIL-212 AC17] tools/list marks every list member a call must send as required")]
    public async Task The_tool_list_marks_demanded_lists()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");

        var wire = await Shared.Value.Registration.Create(provider).AnswerAsync(
            "tools/list", request.RootElement.Clone(), "2", new McpCaller(Guid.NewGuid().ToString()), provider,
            new ApiLiteOptions());

        using var listed = JsonDocument.Parse(wire);
        string[] Required(string name) => listed.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == name)
            .GetProperty("inputSchema").GetProperty("required")
            .EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["extra", "name", "rows", "tags"], Required("l.take"));
        Assert.Equal(["name"], Required("l.loose"));
    }

    private const string Rest = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace Doc
        {
            public sealed record Row(string Sku, int Size, int Count = 1, string? Note = null);

            [ApiController("rows")]
            public sealed class Rows
            {
                [Post("")] public Task<IResult> Take(Row row) => Task.FromResult(Results.Ok());
            }
        }
        """;

    [Fact(DisplayName = "[APIL-212 AC17] the OpenAPI document lists as required exactly the members a request must carry")]
    public void The_document_lists_required_members()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Doc", Rest, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);

        using var document = JsonDocument.Parse(SecOpenApi.Document(assembly));
        var required = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("Row")
            .GetProperty("required").EnumerateArray().Select(x => x.GetString()!).ToArray();

        Assert.Equal(["sku", "size"], required);
    }
}
