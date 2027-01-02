using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class DeclaredDefaultMcpTests
{
    private const string NoId = "00000000-0000-0000-0000-000000000000";

    private const string Tools = """
        public static class Kept
        {
            public static string Text = "";
        }

        [Authorize]
        public class DefaultTools
        {
            public const int Size = 20;

            [McpTool("d.read", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Read(int? page = 5, int size = Size, string? q = "x", string name = "n",
                bool flag = true)
            {
                Kept.Text = System.FormattableString.Invariant($"{page}|{size}|{q}|{name}|{flag}");
                return Act.Run();
            }

            [McpTool("d.more", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> More(
                double ratio = 1.5, System.Guid id = default, string? s = null, int? n = null)
            {
                Kept.Text = System.FormattableString.Invariant(
                    $"{ratio}|{id}|{s ?? "null"}|{(n is null ? "null" : "set")}");
                return Act.Run();
            }
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpRun.Free(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)), loaded: true));

    [Theory(DisplayName = "[APIL-240 AC7] an MCP argument that is not sent takes the declared default, a sent one is "
        + "bound")]
    [InlineData("d.read", "{}", "5|20|x|n|True")]
    [InlineData("d.read", """{"page":null,"size":null,"flag":null}""", "5|20|x|n|True")]
    [InlineData("d.read", """{"page":9,"size":1,"q":"a","name":"b","flag":false}""", "9|1|a|b|False")]
    [InlineData("d.more", "{}", "1.5|" + NoId + "|null|null")]
    [InlineData("d.more", """{"ratio":2.5,"s":"t","n":3}""", "2.5|" + NoId + "|t|set")]
    public void An_argument(string tool, string arguments, string taken)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };

        var answer = session.Call(tool, arguments);

        Assert.False(answer.IsError, answer.Text);
        Assert.Equal(1, session.Ran);
        Assert.Equal(taken, Shared.Value.Assembly.GetType("Mm.Kept")!.GetField("Text")!.GetValue(null));
    }

    [Theory(DisplayName = "[APIL-240 AC7] an MCP argument that cannot be read is refused, never replaced")]
    [InlineData("""{"size":"abc"}""")]
    [InlineData("""{"page":"x"}""")]
    [InlineData("""{"flag":"yes"}""")]
    public void An_unreadable_argument(string arguments)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };

        var answer = session.Call("d.read", arguments);

        Assert.True(answer.IsError);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "[APIL-240 AC7] tools/list publishes a defaulted argument as optional")]
    public void A_defaulted_argument_is_published_optional()
    {
        var provider = new ServiceCollection().BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

        var wire = Shared.Value.Registration.Create(provider)
            .AnswerAsync(
                "tools/list", request.RootElement.Clone(), "1", new McpCaller(Guid.NewGuid().ToString()), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();

        using var document = JsonDocument.Parse(wire);
        var schema = document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(x => x.GetProperty("name").GetString() == "d.read").GetProperty("inputSchema");
        Assert.False(
            schema.TryGetProperty("required", out var required) && required.GetArrayLength() > 0, wire);
    }
}
