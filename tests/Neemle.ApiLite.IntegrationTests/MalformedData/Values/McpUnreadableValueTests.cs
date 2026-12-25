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

    private sealed record Answer(bool Refused, string Text, bool Ran);

    private static async Task<Answer> Call(string tool, string arguments)
    {
        var host = (McpHost)Activator.CreateInstance(Host.Value)!;
        using var request = JsonDocument.Parse(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":" + arguments + "}}");
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var before = Times;

        var wire = await host.AnswerAsync(
            "tools/call", request.RootElement, "1", new McpCaller(Guid.NewGuid().ToString()), services,
            new ApiLiteOptions());

        using var answer = JsonDocument.Parse(wire);
        Assert.True(answer.RootElement.TryGetProperty("result", out var result), wire);
        var refused = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return new Answer(refused, result.GetProperty("content")[0].GetProperty("text").GetString()!, Times != before);
    }

    private static async Task Refused(string tool, string arguments, string named)
    {
        var answer = await Call(tool, arguments);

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
        Refused("things.lines", arguments, path);

    [Fact(DisplayName = "[APIL-207 AC11] a required int member that cannot be read is refused as the required "
                        + "member it is")]
    public async Task A_nested_required_int_names_its_member()
    {
        var answer = await Call("things.lines", """{"lines":[{"count":1.5}]}""");

        Assert.Contains("lines[0] has no readable 'count'", answer.Text, StringComparison.Ordinal);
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
        Refused("things.lines", "{\"lines\":[{\"count\":1," + member[1..] + "]}", path);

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
        Refused("things.tag", arguments, named);

    [Theory(DisplayName = "[APIL-207 AC13] an absent, null, empty or readable Guid set is as before")]
    [InlineData("{}", "-")]
    [InlineData("""{"ids":null}""", "-")]
    [InlineData("""{"ids":[]}""", "[]")]
    [InlineData("{\"ids\":[\"" + Id + "\"]}", "[" + Id + "]")]
    public Task A_guid_set_that_reads_is_unchanged(string arguments, string seen) =>
        Seen("things.tag", arguments, seen);
}
