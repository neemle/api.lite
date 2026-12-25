using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpUnreadableValueTests
{
    private const string Id = "aaaaaaaa-0000-0000-0000-000000000001";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Unread
        {
            public sealed record Line(
                int Count, int? Extra = null, Guid? Owner = null, double? Weight = null, bool? Flag = null,
                string? Note = null, IReadOnlyList<Line>? Children = null);

            public sealed record Loose(JsonLiteValue? Any = null);

            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public static class Ran
            {
                public static int Times;

                public static Task<Outcome<Done>> Saw(params object?[] values)
                {
                    Times++;
                    var seen = string.Join("|", values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)
                        is { } text && v is not null ? text : "-"));
                    return Task.FromResult(Outcome<Done>.Ok(new Done(seen)));
                }
            }

            public sealed class ThingController
            {
                [McpTool("things.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Put(Guid? owner, int? count, double? weight) =>
                    Ran.Saw(owner, count, weight);

                [McpTool("things.scale", Description = "scale", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Scale(double ratio) => Ran.Saw(ratio);

                [McpTool("things.page", Description = "page", Mask = "Refused", View = typeof(DoneView),
                    Arguments = new[] { "size = size | limit" })]
                public Task<Outcome<Done>> Page(int? size) => Ran.Saw(size);

                [McpTool("things.lines", Description = "lines", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Lines(IReadOnlyList<Line>? lines) =>
                    Ran.Saw(lines is null ? "-" : string.Join(";", lines.Select(One)));

                [McpTool("things.tag", Description = "tag", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Tag(IReadOnlyList<Guid>? ids) =>
                    Ran.Saw(ids is null ? "-" : "[" + string.Join(",", ids) + "]");

                [McpTool("things.loose", Description = "loose", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Keep(IReadOnlyList<Loose>? items) =>
                    Ran.Saw(string.Join(";", items!.Select(x => x.Any?.ToJsonString() ?? "-")));

                [McpTool("things.raw", Description = "raw", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Raw(JsonLiteValue? any) => Ran.Saw(any?.ToJsonString());

                [McpTool("things.must", Description = "must", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Must(JsonLiteValue any) => Ran.Saw(any.ToJsonString());

                private static string One(Line l) => string.Join(",",
                    l.Count.ToString(CultureInfo.InvariantCulture), l.Extra?.ToString() ?? "-",
                    l.Owner?.ToString() ?? "-", l.Weight?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    l.Flag?.ToString() ?? "-", l.Note ?? "-",
                    l.Children is null ? "-" : "(" + string.Join(";", l.Children.Select(One)) + ")");
            }

            [McpToolHost]
            public partial class FixtureHost : McpHost
            {
                protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

                protected override Task<string>? Dispatch(
                    string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, services, caller, id, userId, arguments);
            }
        }
        """;

    private static readonly Lazy<Type> Host = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Unread", Source, GeneratorCompileHarness.ShippedReferences()),
            new McpToolGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("Unread.FixtureHost")!;
    });

    private static int Times => (int)Host.Value.Assembly.GetType("Unread.Ran")!.GetField("Times")!.GetValue(null)!;

    private sealed record Answer(bool Refused, string Text, bool Ran, string? Kind);

    private static Task<Answer> Call(string tool, string arguments) =>
        Call(
            (McpHost)Activator.CreateInstance(Host.Value)!,
            EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider(), tool, arguments);

    private static async Task<Answer> Call(McpHost host, IServiceProvider services, string tool, string? arguments)
    {
        var sent = arguments is null ? "" : ",\"arguments\":" + arguments;
        using var request = JsonDocument.Parse(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\"" + sent
            + "}}", new JsonDocumentOptions { MaxDepth = 512 });
        var before = Times;

        var wire = await host.AnswerAsync(
            "tools/call", request.RootElement, "1", new McpCaller(Guid.NewGuid().ToString()), services,
            new ApiLiteOptions());

        using var answer = JsonDocument.Parse(wire);
        Assert.True(answer.RootElement.TryGetProperty("result", out var result), wire);
        var refused = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        var kind = result.TryGetProperty("structuredContent", out var content)
            && content.TryGetProperty("kind", out var named) ? named.GetString() : null;
        return new Answer(
            refused, result.GetProperty("content")[0].GetProperty("text").GetString()!, Times != before, kind);
    }

    private static async Task Refused(string tool, string arguments, string named) =>
        AssertRefused(await Call(tool, arguments), named);

    private static async Task Invalid(string tool, string arguments, string named)
    {
        var answer = await Call(tool, arguments);

        AssertRefused(answer, named);
        Assert.Equal("validation", answer.Kind);
    }

    private static void AssertRefused(Answer answer, string named)
    {
        Assert.True(answer.Refused, $"expected a refusal, got: {answer.Text}");
        Assert.False(answer.Ran, "the action ran for a refused call");
        Assert.Contains(named, answer.Text, StringComparison.Ordinal);
    }

    private static async Task Seen(string tool, string arguments, string seen)
    {
        var answer = await Call(tool, arguments);

        Assert.False(answer.Refused, $"expected the action to answer, got: {answer.Text}");
        Assert.True(answer.Ran);
        Assert.Equal(seen, answer.Text);
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC11] an int member of a list record that is not a 32-bit integer is refused "
                          + "naming its path, required or optional, and the action does not run")]
    [InlineData("""{"lines":[{"count":1.5}]}""", "lines[0]")]
    [InlineData("""{"lines":[{"count":3000000000}]}""", "lines[0]")]
    [InlineData("""{"lines":[{"count":"abc"}]}""", "lines[0]")]
    [InlineData("""{"lines":[{"count":1},{"count":1,"extra":1.5}]}""", "lines[1].extra must be")]
    [InlineData("""{"lines":[{"count":1,"extra":3000000000}]}""", "lines[0].extra must be")]
    [InlineData("""{"lines":[{"count":1,"extra":"abc"}]}""", "lines[0].extra must be")]
    [InlineData("""{"lines":[{"count":1,"children":[{"count":1,"extra":1.5}]}]}""",
        "lines[0].children[0].extra must be")]
    public Task A_nested_int_that_cannot_be_read_is_refused(string arguments, string path) =>
        Invalid("things.lines", arguments, path);

    [Fact(DisplayName = "[APIL-207 AC11] a required int member that cannot be read is refused as the required "
                        + "member it is")]
    public async Task A_nested_required_int_names_its_member()
    {
        var answer = await Call("things.lines", """{"lines":[{"count":1.5}]}""");

        Assert.Contains("lines[0] has no readable 'count'", answer.Text, StringComparison.Ordinal);
        Assert.Equal("validation", answer.Kind);
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC13] an optional member of a list record of the wrong kind, or unreadable "
                          + "for its type, is refused naming its path")]
    [InlineData("""{"owner":"junk"}""", "lines[0].owner must be a UUID")]
    [InlineData("""{"owner":7}""", "lines[0].owner must be a UUID")]
    [InlineData("""{"extra":true}""", "lines[0].extra must be a whole number")]
    [InlineData("""{"extra":{}}""", "lines[0].extra must be a whole number")]
    [InlineData("""{"weight":"heavy"}""", "lines[0].weight must be a finite number")]
    [InlineData("""{"weight":[]}""", "lines[0].weight must be a finite number")]
    [InlineData("""{"flag":"yes"}""", "lines[0].flag must be a boolean")]
    [InlineData("""{"flag":1}""", "lines[0].flag must be a boolean")]
    [InlineData("""{"note":7}""", "lines[0].note must be a string")]
    [InlineData("""{"note":{}}""", "lines[0].note must be a string")]
    public Task An_optional_member_that_cannot_be_read_is_refused(string member, string path) =>
        Invalid("things.lines", "{\"lines\":[{\"count\":1," + member[1..] + "]}", path);

    [Theory(DisplayName = "[APIL-207 AC13] an optional member that is absent, JSON null or (where it means not sent) "
                          + "empty stays unsent, and a readable one is read")]
    [InlineData("""{"lines":[{"count":1}]}""", "1,-,-,-,-,-,-")]
    [InlineData(
        """{"lines":[{"count":1,"extra":null,"owner":null,"weight":null,"flag":null,"note":null,"children":null}]}""",
        "1,-,-,-,-,-,-")]
    [InlineData("""{"lines":[{"count":1,"extra":"","owner":"","weight":"","flag":"","note":""}]}""",
        "1,-,-,-,-,,-")]
    [InlineData("""{"lines":[{"count":"2","extra":"3","weight":"1.5","flag":false,"note":"x","children":[]}]}""",
        "2,3,-,1.5,False,x,()")]
    public Task A_member_that_was_not_sent_stays_unsent(string arguments, string seen) =>
        Seen("things.lines", arguments, seen);

    [Fact(DisplayName = "[APIL-207 AC13] a member that takes any JSON value is not held to a form")]
    public Task A_member_of_any_kind_is_taken() =>
        Seen("things.loose", """{"items":[{"any":7},{"any":"x"},{}]}""", "7;\"x\";-");

    [Theory(DisplayName = "[SEC][APIL-207 AC13] an unreadable optional top-level argument is refused naming it, and "
                          + "the action does not run")]
    [InlineData("""{"owner":"junk"}""", "owner must be a UUID; got \"junk\"")]
    [InlineData("""{"count":"abc"}""", "count must be a whole number; got \"abc\"")]
    [InlineData("""{"count":"1.5"}""", "count must be a whole number")]
    [InlineData("""{"weight":"heavy"}""", "weight must be a finite number; got \"heavy\"")]
    [InlineData("""{"owner":7}""", "owner")]
    [InlineData("""{"count":1.5}""", "count")]
    public Task An_unreadable_optional_argument_is_refused(string arguments, string named) =>
        Refused("things.put", arguments, named);

    [Theory(DisplayName = "[APIL-207 AC13] an optional top-level argument absent, JSON null or empty stays unsent")]
    [InlineData("{}")]
    [InlineData("""{"owner":null,"count":null,"weight":null}""")]
    [InlineData("""{"owner":"","count":"","weight":""}""")]
    public Task An_argument_that_was_not_sent_stays_unsent(string arguments) =>
        Seen("things.put", arguments, "-|-|-");

    [Fact(DisplayName = "[APIL-207 AC13] readable optional arguments reach the action")]
    public Task Readable_arguments_reach_the_action() =>
        Seen("things.put", $$"""{"owner":"{{Id}}","count":"4","weight":2.5}""", $"{Id}|4|2.5");

    [Theory(DisplayName = "[SEC][APIL-207 AC12] a number that is not finite is refused, as a numeric string and as a "
                          + "number, top-level optional, top-level required and nested")]
    [InlineData("things.put", """{"weight":"NaN"}""", "weight")]
    [InlineData("things.put", """{"weight":"Infinity"}""", "weight")]
    [InlineData("things.put", """{"weight":"-Infinity"}""", "weight")]
    [InlineData("things.put", """{"weight":"1e999"}""", "weight")]
    [InlineData("things.put", """{"weight":1e999}""", "weight")]
    [InlineData("things.scale", """{"ratio":"NaN"}""", "Refused")]
    [InlineData("things.scale", """{"ratio":"Infinity"}""", "Refused")]
    [InlineData("things.scale", """{"ratio":"-Infinity"}""", "Refused")]
    [InlineData("things.scale", """{"ratio":"1e999"}""", "Refused")]
    [InlineData("things.scale", """{"ratio":1e999}""", "ratio")]
    [InlineData("things.lines", """{"lines":[{"count":1,"weight":"NaN"}]}""", "lines[0].weight must be")]
    [InlineData("things.lines", """{"lines":[{"count":1,"weight":"Infinity"}]}""", "lines[0].weight must be")]
    [InlineData("things.lines", """{"lines":[{"count":1,"weight":1e999}]}""", "lines[0].weight must be")]
    public Task A_number_that_is_not_finite_is_refused(string tool, string arguments, string named) =>
        Refused(tool, arguments, named);

    [Theory(DisplayName = "[SEC][APIL-207 AC13] every spelling of an aliased optional argument is read or refused")]
    [InlineData("""{"size":"x"}""", "size must be a whole number")]
    [InlineData("""{"limit":"x"}""", "limit must be a whole number")]
    [InlineData("""{"size":3,"limit":"x"}""", "limit must be a whole number")]
    public Task An_unreadable_alias_is_refused(string arguments, string named) =>
        Refused("things.page", arguments, named);

    [Theory(DisplayName = "[SEC][APIL-207 AC13] every element of a Guid set must be a UUID string")]
    [InlineData("""{"ids":["junk"]}""", "ids[0]")]
    [InlineData("{\"ids\":[\"" + Id + "\",7]}", "ids[1]")]
    [InlineData("{\"ids\":[\"" + Id + "\",null]}", "ids[1]")]
    [InlineData("{\"ids\":[\"" + Id + "\",\"\"]}", "ids[1]")]
    [InlineData("""{"ids":[{}]}""", "ids[0]")]
    public Task A_guid_set_element_that_is_not_a_uuid_is_refused(string arguments, string named) =>
        Invalid("things.tag", arguments, named);

    [Theory(DisplayName = "[APIL-207 AC13] an absent, null, empty or readable Guid set is as before")]
    [InlineData("{}", "-")]
    [InlineData("""{"ids":null}""", "-")]
    [InlineData("""{"ids":[]}""", "[]")]
    [InlineData("{\"ids\":[\"" + Id + "\"]}", "[" + Id + "]")]
    public Task A_guid_set_that_reads_is_unchanged(string arguments, string seen) =>
        Seen("things.tag", arguments, seen);

    // 803 provenance: APIL-207, pass FULL, round 1.
    [Fact]
    public Task A_duplicate_nested_member_cannot_hide_an_unreadable_value() =>
        Refused(
            "things.lines",
            """{"lines":[{"count":1.5,"count":1}]}""",
            "lines[0].count");

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a member sent more than once in a list record is refused naming its "
                          + "path, readable or not, at every depth and in every set")]
    [InlineData("things.lines", """{"lines":[{"count":1,"count":2}]}""", "lines[0].count appears more than once")]
    [InlineData("things.lines", """{"lines":[{"count":1},{"count":1,"note":"a","note":null}]}""",
        "lines[1].note appears more than once")]
    [InlineData("things.lines", """{"lines":[{"count":1,"children":[{"count":1,"extra":"abc","extra":2}]}]}""",
        "lines[0].children[0].extra appears more than once")]
    [InlineData("things.lines", """{"lines":[{"count":1,"children":[{"count":1}],"children":[]}]}""",
        "lines[0].children appears more than once")]
    [InlineData("things.loose", """{"items":[{"any":1,"any":2}]}""", "items[0].any appears more than once")]
    public Task A_repeated_member_is_refused(string tool, string arguments, string named) =>
        Invalid(tool, arguments, named);

    private static string Arrays(int levels) => new string('[', levels) + new string(']', levels);

    private static string Objects(int levels) =>
        string.Concat(Enumerable.Repeat("{\"k\":", levels)) + "1" + new string('}', levels);

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a JSON value nested deeper than 64 levels is refused naming it, as "
                          + "an optional argument and as a member of a list record")]
    [InlineData("things.raw", """{"any":#}""", "any must be a JSON value nested at most 64 levels")]
    [InlineData("things.loose", """{"items":[{},{"any":#}]}""", "items[1].any must be a JSON value")]
    public async Task A_value_nested_too_deep_is_refused(string tool, string arguments, string named)
    {
        await Invalid(tool, arguments.Replace("#", Arrays(65), StringComparison.Ordinal), named);
        await Invalid(tool, arguments.Replace("#", Objects(65), StringComparison.Ordinal), named);
    }

    [Fact(DisplayName = "[SEC][APIL-207 AC13] a required JSON value nested deeper than 64 levels is refused with the "
                        + "Mask and the action does not run")]
    public Task A_required_value_nested_too_deep_is_refused() =>
        Refused("things.must", "{\"any\":" + Arrays(65) + "}", "Refused");

    [Theory(DisplayName = "[APIL-207 AC13] a JSON value nested 64 levels is read, and one not sent stays unsent")]
    [InlineData("things.raw")]
    [InlineData("things.must")]
    public async Task A_value_nested_at_the_limit_is_read(string tool)
    {
        await Seen(tool, "{\"any\":" + Arrays(64) + "}", Arrays(64));
        await Seen(tool, "{\"any\":" + Objects(64) + "}", Objects(64));
        await Seen("things.raw", """{"any":null}""", "-");
    }

    private sealed class HandHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("hand.tool", "hand built", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
            JsonElement arguments) => Task.FromResult(McpWire.ToolText(id, "ran"));
    }

    private sealed class RuntimeHost : McpHost;

    private static Task<Answer> CallKind(string kind, string? arguments)
    {
        var services = EndpointRuntimeHarness.BaseServices(null);
        var registry = new InMemoryMcpToolRegistry(() => []);
        registry.Add(new McpRuntimeTool(
            new McpToolSpec("rt.tool", "added at run time", []), null,
            new McpToolSecurity(McpToolAccess.Authenticated),
            call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran"))));
        if (kind == "runtime") services.AddSingleton<IMcpToolRegistry>(registry);
        var provider = services.BuildServiceProvider();
        return kind switch
        {
            "generated" => Call((McpHost)Activator.CreateInstance(Host.Value)!, provider, "things.put", arguments),
            "hand-built" => Call(new HandHost(), provider, "hand.tool", arguments),
            _ => Call(new RuntimeHost(), provider, "rt.tool", arguments),
        };
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC13] 'arguments' that is not an object is refused and no tool runs, when "
                          + "every argument is optional or there is none")]
    [MemberData(nameof(NotAnObject))]
    public async Task Arguments_that_are_no_object_are_refused(string kind, string arguments)
    {
        var answer = await CallKind(kind, arguments);

        AssertRefused(answer, "'arguments' must be a JSON object");
        Assert.Equal("validation", answer.Kind);
    }

    [Theory(DisplayName = "[APIL-207 AC13] absent and JSON null 'arguments' are accepted")]
    [MemberData(nameof(NotSent))]
    public async Task Arguments_that_were_not_sent_are_accepted(string kind, string? arguments)
    {
        var answer = await CallKind(kind, arguments);

        Assert.False(answer.Refused, $"expected the tool to answer, got: {answer.Text}");
    }

    private static readonly string[] Kinds = ["generated", "hand-built", "runtime"];

    public static TheoryData<string, string> NotAnObject()
    {
        var data = new TheoryData<string, string>();
        foreach (var kind in Kinds)
            foreach (var arguments in new[] { "7", "\"x\"", "[]", "true", "[{\"owner\":1}]" })
                data.Add(kind, arguments);
        return data;
    }

    public static TheoryData<string, string?> NotSent()
    {
        var data = new TheoryData<string, string?>();
        foreach (var kind in Kinds)
        {
            data.Add(kind, null);
            data.Add(kind, "null");
        }
        return data;
    }
}
