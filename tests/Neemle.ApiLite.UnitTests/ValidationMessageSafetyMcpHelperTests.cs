using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationMessageSafetyMcpHelperTests
{
    private static readonly UTF8Encoding Strict = new(false, true);

    public static TheoryData<string> CaseNames() => ValidationMessageSafetyTests.CaseNames();

    public static TheoryData<string> LoneSurrogateNames() => ValidationMessageSafetyTests.LoneSurrogateNames();

    [Theory(DisplayName = "[SEC][UC-024] the MCP tool-error envelope parses and carries the message text, whatever characters it holds")]
    [MemberData(nameof(CaseNames))]
    public void The_envelope_carries_the_text(string name)
    {
        var message = ValidationMessageSafetyTests.Cases[name];

        var envelope = McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, message);

        using var document = JsonDocument.Parse(Strict.GetBytes(envelope));
        var root = document.RootElement;
        Assert.Equal(
            ["schemaVersion", "type", "kind", "message"],
            root.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("tool_error", root.GetProperty("type").GetString());
        Assert.Equal("validation", root.GetProperty("kind").GetString());
        Assert.Equal(message, root.GetProperty("message").GetString());
    }

    [Theory(DisplayName = "[SEC][UC-024] the MCP tool error carries the message in its text content and in its structured content")]
    [MemberData(nameof(CaseNames))]
    public void The_tool_error_carries_the_text_twice(string name)
    {
        var message = ValidationMessageSafetyTests.Cases[name];

        var line = McpWire.ToolError("1", message, McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, message));

        using var document = JsonDocument.Parse(Strict.GetBytes(line));
        var result = document.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal(message, result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(message, result.GetProperty("structuredContent").GetProperty("message").GetString());
    }

    [Theory(DisplayName = "[SEC][UC-024] the MCP tool-error envelope writes a lone surrogate as U+FFFD and parses, so no message makes it throw or change the document")]
    [MemberData(nameof(LoneSurrogateNames))]
    public void A_lone_surrogate_is_written_as_the_replacement_character(string name)
    {
        var message = ValidationMessageSafetyTests.LoneSurrogates[name];

        var envelope = McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, message);

        using var document = JsonDocument.Parse(Strict.GetBytes(envelope));
        Assert.Equal(
            ["schemaVersion", "type", "kind", "message"],
            document.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(ValidationMessageSafetyTests.Replaced(message), document.RootElement.GetProperty("message").GetString());
    }
}
