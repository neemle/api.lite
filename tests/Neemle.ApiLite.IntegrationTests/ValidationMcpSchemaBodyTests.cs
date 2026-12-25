using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-121 AC 3 and AC 10: a call that violates a published keyword is answered with the validator's text, and the
// action is not called.
[Trait("Layer", "Integration")]
public sealed class ValidationMcpSchemaBodyTests
{
    private const string Source = """
        #nullable enable
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Shop
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Order(
                [property: Maximum(10)] int? Count,
                [property: OneOf("a", "b")] string? Kind,
                [property: MaxItems(2)] IReadOnlyList<string>? Tags,
                [property: MinItems(2)] IReadOnlyList<string>? Labels,
                [property: Valid] IReadOnlyList<Line>? Lines);

            public sealed record Line([property: Maximum(3)] int Size);

            public static class Reached
            {
                public static int Count;
            }

            public sealed class Orders
            {
                [McpTool("order.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Put(Order body)
                {
                    System.Threading.Interlocked.Increment(ref Reached.Count);
                    return Task.FromResult(Outcome<Done>.Ok(
                        new Done("ran:" + string.Join("|", body.Tags ?? new List<string>()))));
                }
            }

            [McpToolHost]
            public partial class ShopHost : McpHost;
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => AsTypedFixture.Load(
        "ShopTools", Source, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator()));

    private static Task<(bool Refused, string Text)> Put(string arguments) =>
        AsTypedFixture.Call(Built.Value, "Shop.ShopHost", "order.put", arguments);

    private static int Calls => (int)Built.Value.GetType("Shop.Reached")!.GetField("Count")!.GetValue(null)!;

    [Fact(DisplayName = "[SEC][UC-026] the served list states the bounds and the set of the arguments")]
    public void The_list_states_the_rules()
    {
        var listed = McpToolsListJson.Render(
            (IReadOnlyList<McpToolSpec>)Built.Value.GetType("Shop.ShopHost")!
                .GetMethod("GeneratedCatalogue", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!,
            new Dictionary<string, string>(StringComparer.Ordinal));

        Assert.Contains("\"count\":{\"type\":\"integer\",\"maximum\":10}", listed, StringComparison.Ordinal);
        Assert.Contains("\"kind\":{\"type\":\"string\",\"enum\":[\"a\",\"b\"]}", listed, StringComparison.Ordinal);
        Assert.Contains("\"tags\":{\"type\":\"array\",\"maxItems\":2}", listed, StringComparison.Ordinal);
        Assert.Contains("\"labels\":{\"type\":\"array\",\"minItems\":2}", listed, StringComparison.Ordinal);
        Assert.Contains("\"lines\":{\"type\":\"array\"", listed, StringComparison.Ordinal);
        Assert.DoesNotContain("\"maximum\":3", listed, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-026] a call outside a published keyword is refused with the validator's text")]
    [InlineData("""{"count":11}""", "Count must be at most 10")]
    [InlineData("""{"kind":"c"}""", "Kind must be one of: a, b")]
    [InlineData("""{"tags":["a","b","c"]}""", "Tags must have at most 2 items")]
    [InlineData("""{"labels":["a"]}""", "Labels must have at least 2 items")]
    public async Task A_violating_call_is_refused(string arguments, string message)
    {
        var before = Calls;

        await AsTypedFixture.Refuses(Put(arguments), message);

        Assert.Equal(before, Calls);
    }

    [Fact(DisplayName = "[SEC][UC-026] a rule of a nested element is enforced though the list does not state it")]
    public async Task A_nested_rule_is_enforced()
    {
        var before = Calls;

        var answer = await Put("""{"lines":[{"size":4}]}""");

        Assert.True(answer.Refused);
        Assert.Contains("must be at most 3", answer.Text, StringComparison.Ordinal);
        Assert.Equal(before, Calls);
    }

    [Fact(DisplayName = "[UC-025] a call inside the keywords runs the action with a padded set element as sent")]
    public async Task A_call_inside_the_keywords_runs()
    {
        var before = Calls;

        Assert.Equal((false, "ran: a |b"), await Put("""{"count":10,"kind":"b","tags":[" a ","b"]}"""));
        Assert.Equal(before + 1, Calls);
    }
}
