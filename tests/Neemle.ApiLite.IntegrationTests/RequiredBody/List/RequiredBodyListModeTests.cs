using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-127 and APIL-129: in list mode the required members a REST body or a tool call leaves out are entries of errors.
// One source built in both modes, so what must not change is compared.
[Trait("Layer", "Integration")]
public sealed class RequiredBodyListModeTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace ReqList
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Line(string Sku);

            public sealed record Order(
                string Name, int Size, List<Line> Lines, [property: MinLength(2)] string? Code = "ok");

            public sealed record Named([property: Required] string Label, int Size);

            public sealed record Bare(string Name, int Size);

            public sealed record Basket([property: MinLength(2)] string Name, List<string> Tags, List<string> Marks);

            public sealed record Bag(string Name, List<string> Tags, List<string> Marks);

            [ApiController("reqlist")]
            public sealed class ReqController
            {
                private static Task<Outcome<Done>> Saw() => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));

                [Post("order")] public Task<Outcome<Done>> One(Order body) => Saw();

                [Post("named")] public Task<Outcome<Done>> Two(Named body) => Saw();

                [Post("bare")] public Task<Outcome<Done>> Three(Bare body) => Saw();

                [McpTool("t.ruled", Description = "ruled", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Ruled(Basket basket) => Saw();

                [McpTool("t.bare", Description = "bare", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Unruled(Bag bag) => Saw();

                [McpTool("t.renamed", Description = "renamed", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["bag.Tags = labels"])]
                public Task<Outcome<Done>> Renamed(Bag bag) => Saw();
            }

            [McpToolHost]
            public partial class ReqMcp : McpHost;
        }
        """;

    private static readonly Lazy<Assembly> Listed = new(() => Load("list"));

    private static readonly Lazy<Assembly> First = new(() => Load("first"));

    private static Assembly Load(string errors)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ReqList", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = errors,
            }),
            new ApiGenerator(), new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static async Task<(int Status, string Text)> Post(Assembly assembly, string route, string body)
    {
        await using var services = BaseServices(Guid.NewGuid().ToString()).BuildServiceProvider();
        var endpoint = Endpoints(assembly, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/reqlist/" + route);
        var answer = await InvokeAsync(endpoint, services, new Dictionary<string, string>(), context =>
        {
            context.Request.Method = "POST";
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
        return (answer.StatusCode, answer.Text);
    }

    private static string Message(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("error").GetString()!;
    }

    private static string[] Entries(JsonElement listed) =>
    [
        .. listed.GetProperty("errors").EnumerateArray().Select(e =>
            e.GetProperty("field").GetString() + "|" + e.GetProperty("code").GetString() + "|"
            + e.GetProperty("message").GetString()),
    ];

    private static string[] EntriesOf(string text)
    {
        using var document = JsonDocument.Parse(text);
        return Entries(document.RootElement);
    }

    [Fact(DisplayName = "[APIL-127] every member left out is listed, and error is the first-error answer")]
    public async Task Every_missing_member_is_listed()
    {
        const string body = """{"lines":[{}]}""";

        var listed = await Post(Listed.Value, "order", body);
        var first = await Post(First.Value, "order", body);

        Assert.Equal((400, 400), (listed.Status, first.Status));
        Assert.Equal(Message(first.Text), Message(listed.Text));
        Assert.Equal(
            new[]
            {
                "name|required|name is required", "size|required|size is required",
                "lines[0].sku|required|lines[0].sku is required",
            },
            EntriesOf(listed.Text));
        Assert.DoesNotContain("\"errors\"", first.Text, Ordinal);
    }

    [Fact(DisplayName = "[APIL-127] a missing member follows the errors of the rules")]
    public async Task A_missing_member_follows_the_rules()
    {
        var listed = await Post(Listed.Value, "order", """{"name":"a","lines":[],"code":"x"}""");

        Assert.Equal("Code must be at least 2 characters", Message(listed.Text));
        Assert.Equal(
            new[] { "code|minLength|Code must be at least 2 characters", "size|required|size is required" },
            EntriesOf(listed.Text));
    }

    [Fact(DisplayName = "[APIL-127] a member a rule reports is listed once, in the rule's words")]
    public async Task A_reported_member_is_listed_once()
    {
        const string body = """{"size":1}""";

        var listed = await Post(Listed.Value, "named", body);
        var first = await Post(First.Value, "named", body);

        Assert.Equal(Message(first.Text), Message(listed.Text));
        Assert.Single(EntriesOf(listed.Text), entry => entry.StartsWith("label|required|", Ordinal));
    }

    [Theory(DisplayName = "[APIL-127] a body with no rules, and one the codec cannot read, list what is missing")]
    [InlineData("{}", "name|required|name is required", "size|required|size is required")]
    [InlineData("""{"name":1}""", "size|required|size is required", null)]
    public async Task A_body_without_rules_is_listed(string body, string one, string? other)
    {
        var listed = await Post(Listed.Value, "bare", body);
        var first = await Post(First.Value, "bare", body);

        Assert.Equal(400, listed.Status);
        Assert.Equal(Message(first.Text), Message(listed.Text));
        Assert.Equal(other is null ? new[] { one } : new[] { one, other }, EntriesOf(listed.Text));
    }

    [Theory(DisplayName = "[APIL-127] a complete body runs, and a body that is no JSON answers as in first-error mode")]
    [InlineData("""{"name":"a","size":1}""", 200)]
    [InlineData("not json", 400)]
    public async Task Other_answers_are_unchanged(string body, int status)
    {
        var listed = await Post(Listed.Value, "bare", body);

        Assert.Equal(await Post(First.Value, "bare", body), listed);
        Assert.Equal(status, listed.Status);
    }

    private static async Task<(bool Refused, string Text, string[] Errors)> Call(
        Assembly assembly, string tool, string arguments)
    {
        await using var services = BaseServices(null).BuildServiceProvider();
        var host = Activator.CreateInstance(assembly.GetType("ReqList.ReqMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var user = Guid.NewGuid();
        var wire = await (Task<string>)dispatch.Invoke(
            host, [tool, services, new McpCaller(user.ToString()), "1", user, parsed.RootElement])!;
        using var document = JsonDocument.Parse(wire);
        var result = document.RootElement.GetProperty("result");
        var listed = result.TryGetProperty("structuredContent", out var structured)
            && structured.ValueKind == JsonValueKind.Object && structured.TryGetProperty("errors", out _);
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString()!,
            listed ? Entries(structured) : []);
    }

    private static async Task AssertListed(string tool, string arguments, params string[] errors)
    {
        var listed = await Call(Listed.Value, tool, arguments);
        var first = await Call(First.Value, tool, arguments);

        Assert.Equal((true, first.Text), (listed.Refused, listed.Text));
        Assert.Equal(errors, listed.Errors);
        Assert.Empty(first.Errors);
    }

    [Fact(DisplayName = "[APIL-129] the lists a call leaves out follow the errors of the rules")]
    public Task Unsent_lists_follow_the_rules() => AssertListed(
        "t.ruled", """{"name":"a","marks":null}""", "name|minLength|Name must be at least 2 characters",
        "tags|required|tags is required", "marks|required|marks must not be null");

    [Fact(DisplayName = "[APIL-129] with no rules every list left out is listed")]
    public Task Unsent_lists_are_listed_without_rules() => AssertListed(
        "t.bare", """{"name":"a"}""", "tags|required|tags is required", "marks|required|marks is required");

    [Fact(DisplayName = "[APIL-129] a renamed list is named as the client sends it")]
    public Task A_renamed_list_is_named_as_sent() => AssertListed(
        "t.renamed", """{"name":"a","marks":[]}""", "labels|required|labels is required");

    [Theory(DisplayName = "[APIL-129] a call that sends its lists runs in both modes")]
    [InlineData("t.ruled", """{"name":"ab","tags":[],"marks":[]}""")]
    [InlineData("t.bare", """{"name":"a","tags":[],"marks":[]}""")]
    public async Task A_complete_call_runs(string tool, string arguments)
    {
        var listed = await Call(Listed.Value, tool, arguments);

        Assert.False(listed.Refused, listed.Text);
        Assert.False((await Call(First.Value, tool, arguments)).Refused);
    }
}
