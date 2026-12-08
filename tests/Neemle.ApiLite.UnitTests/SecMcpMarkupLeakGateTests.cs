using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, injection (prose): free text that carries the markup of a captured tool call is refused by the
// opt-in gate unless the markup is quoted in a code span or fence; a stored leak would render to every later reader.
[Trait("Layer", "Unit")]
public sealed class SecMcpMarkupLeakGateTests
{
    private static readonly string[] Declared = ["content", "title"];

    // The markup is built from pieces so that no source line of this file is itself a complete tag.
    private static string Open(string name) => "<" + name + ">";

    private static string Close(string name) => "<" + "/" + name + ">";

    private static readonly string Ns = "antml" + ":";

    public static TheoryData<string> Leaks => new()
    {
        "before " + Open("parameter") + "x",
        "<invoke name=\"remember\">",
        "tail" + Close("function_calls"),
        "x" + Close(Ns + "parameter"),
        Open(Ns + "invoke") + " then text",
        "body" + Close("content"),
        "line one\n" + Open("parameter") + "\nline three",
    };

    [Theory(DisplayName = "[SEC][UC-011] free text carrying captured tool-call markup outside a code span or fence "
                          + "is refused, whatever surrounds it")]
    [MemberData(nameof(Leaks))]
    public void Leaked_markup_is_refused(string value)
    {
        var refusal = Validate(value);

        Assert.NotNull(refusal);
        Assert.Contains("Leaked tool-call markup", refusal, StringComparison.Ordinal);
        Assert.Contains("'content'", refusal, StringComparison.Ordinal);
    }

    public static TheoryData<string> Quoted => new()
    {
        "report: `" + Open("parameter") + "`",
        "report: ``" + Close("function_calls") + "``",
        "```\n" + Open("invoke") + "\n```",
        "~~~xml\n" + Open("parameter") + "x" + Close("parameter") + "\n~~~",
        "a < b and c > d",
        "no markup at all",
    };

    [Theory(DisplayName = "[SEC][UC-011] the same characters inside an inline code span or a fenced block, and text "
                          + "with no wrapper element, are admitted")]
    [MemberData(nameof(Quoted))]
    public void Quoted_markup_and_plain_text_are_admitted(string value)
    {
        Assert.Null(Validate(value));
    }

    [Fact(DisplayName = "[SEC][UC-011] an argument the host does not declare as prose is not scanned and a value "
                        + "that is not a string is ignored, so the gate only judges what the host asked it to")]
    public void Only_prose_string_arguments_are_judged()
    {
        using var doc = JsonDocument.Parse(
            "{\"content\":\"x" + Close("parameter") + "\",\"title\":7,\"other\":\"" + Open("invoke") + "\"}");

        var refusal = McpMarkupLeakGate.Validate("t", Declared, doc.RootElement, name => name == "title");
        var scanned = McpMarkupLeakGate.Validate("t", Declared, doc.RootElement, name => name is "title" or "other");

        Assert.Null(refusal);
        Assert.NotNull(scanned);
        Assert.Contains("'other'", scanned, StringComparison.Ordinal);
        Assert.DoesNotContain("'title'", scanned, StringComparison.Ordinal);
    }

    private static string? Validate(string value)
    {
        using var doc = JsonDocument.Parse("{\"content\":" + JsonSerializer.Serialize(value) + "}");
        return McpMarkupLeakGate.Validate("note.add", Declared, doc.RootElement, name => name == "content");
    }
}
