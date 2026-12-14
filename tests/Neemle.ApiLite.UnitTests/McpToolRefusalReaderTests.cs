using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): how far McpToolGenerator reads the body of an action to learn which refusals it can
// answer with. A body it can read completely makes an undeclared PublishedRefusals entry a build error; a body it
// cannot read completely (a call that is no Outcome factory, a refusal worded by something that is no constant, a
// conditional nested deeper than the reader follows) makes the check stand down, which is why an entry nothing in the
// body spells is then accepted. Each row is one way the reading stops, and the last rows are the ways it must NOT
// stop: a return inside a local function belongs to the function.
[Trait("Layer", "Unit")]
public sealed class McpToolRefusalReaderTests
{
    private const string NotFound = "Neemle.ApiLite.Outcome<Thing>.NotFound";
    private const string Other =
        " private static Task<Neemle.ApiLite.Outcome<Thing>> Other() => throw new NotImplementedException();";
    private const string Why = " private static string Why() { return \"x\"; }";
    private const string Chain = "id == default ? ";

    private static string Five(string last, string[] arms) =>
        string.Concat(arms.Select(a => Chain + a + " : ")) + last;

    private static readonly string[] FiveRefusals =
        [$"{NotFound}(\"a\")", $"{NotFound}(\"b\")", $"{NotFound}(\"c\")", $"{NotFound}(\"d\")", $"{NotFound}(\"e\")"];

    private static readonly string[] FiveWords = ["\"a\"", "\"b\"", "\"c\"", "\"d\"", "\"e\""];

    // (label, body of the action and the members after it)
    public static TheoryData<string, string> Unreadable_bodies => new()
    {
        { "a conditional nested deeper than the reader follows",
            "{ return " + Five($"{NotFound}(\"f\")", FiveRefusals) + "; }" },
        { "a conditional whose first arm is no Outcome factory",
            "{ return " + Chain + $"await Other() : {NotFound}(\"a\"); " + "}" + Other },
        { "a conditional whose second arm is no Outcome factory",
            "{ return " + Chain + $"{NotFound}(\"a\") : await Other(); " + "}" + Other },
        { "a refusal worded by nameof, which is no call the reader follows",
            $"{{ return {NotFound}(nameof(id)); }}" },
        { "a refusal worded by a method with a block body", $"{{ return {NotFound}(Why()); }}" + Why },
        { "a refusal worded by a conditional whose first arm cannot be read",
            $"{{ return {NotFound}({Chain}Why() : \"b\"); }}" + Why },
        { "a refusal worded by a conditional whose second arm cannot be read",
            $"{{ return {NotFound}({Chain}\"b\" : Why()); }}" + Why },
        { "a refusal worded by a conditional nested deeper than the reader follows",
            $"{{ return {NotFound}(" + Five("\"f\"", FiveWords) + "); }" },
        { "a refusal worded by a parameter, which is no constant", $"{{ return {NotFound}(title!); }}" },
    };

    [Theory(DisplayName = "a body the reader cannot read completely stands the published-refusal check down")]
    [MemberData(nameof(Unreadable_bodies))]
    public void An_unreadable_body_accepts_an_entry_nothing_spells(string label, string body)
    {
        Assert.Empty(Run(NoModel(Source(
            Named(("PublishedRefusals", "new[] { \"anything\" }")), body: body, asynchronous: "async "))));
        Assert.NotEmpty(label);
    }

    [Fact(DisplayName = "a refusal built with two arguments is no refusal the reader knows, so the check stands down")]
    public void A_two_argument_refusal_is_not_followed()
    {
        var source = NoModel(Source(
            Named(("PublishedRefusals", "new[] { \"anything\" }")),
            body: $"{{ return {NotFound}(\"a\", \"b\"); }}", asynchronous: "async "))
            .Replace(
                "public static Outcome<T> NotFound(string message) => new();",
                "public static Outcome<T> NotFound(string message) => new();\n"
                + "public static Outcome<T> NotFound(string message, string more) => new();",
                StringComparison.Ordinal);

        Assert.Empty(Run(source));
    }

    [Fact(DisplayName = "a return inside a local function is the function's and does not end the reading")]
    public void A_local_function_return_is_not_the_actions()
    {
        var reported = Assert.Single(Run(NoModel(Source(
            Named(("PublishedRefusals", "new[] { \"unreachable\" }")),
            body: $"{{ string Local() {{ return \"x\"; }} return {NotFound}(\"gone\"); }}", asynchronous: "async "))));

        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains("which this action cannot answer with", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an EntryMask that opens a placeholder it never closes is its own bytes, not a refusal")]
    public void An_unclosed_entry_mask_is_a_literal()
    {
        Assert.Empty(Run(NoModel(Source(Named(("EntryMask", "\"entry {id\"")), "Guid id"))));
    }

    [Fact(DisplayName = "a Mask that opens with its placeholder is written with the echo first and no empty text")]
    public void A_mask_may_open_with_its_placeholder()
    {
        var source = NoModel(Source(Named(("Mask", "\"{title} not found\"")), "Guid? id, string? title"));
        var compilation = GeneratorCompileHarness.Compile(
            "McpMaskFirst", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.Empty(run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)));

        var text = GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs"));
        Assert.Contains("global::Neemle.ApiLite.McpArgs.Echo(__k1) + \" not found\"", text);
        Assert.DoesNotContain("\"\" + global::Neemle.ApiLite.McpArgs.Echo(__k1)", text);
    }
}
