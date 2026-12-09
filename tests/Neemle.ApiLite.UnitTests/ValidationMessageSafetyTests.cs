using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationMessageSafetyTests
{
    internal static readonly IReadOnlyDictionary<string, string> Cases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plain"] = "Name is required",
        ["quote"] = "say \"no\"",
        ["backslash"] = "a\\b",
        ["trailing backslash"] = "ends\\",
        ["newline"] = "a\nb",
        ["carriage return"] = "a\rb",
        ["tab"] = "a\tb",
        ["nul"] = "a\u0000b",
        ["unit separator"] = "a\u001Fb",
        ["backspace and form feed"] = "a\bb\fc",
        ["space and delete kept"] = "a b\u007Fc",
        ["line separator"] = "a\u2028b\u2029c",
        ["json fragment"] = "\",\"x\":\"",
        ["json fragment with a backslash"] = "\\\",\"x\":\"y\\",
        ["emoji"] = "ok \uD83D\uDE00 done",
        ["accents"] = "Naïve café Ünïcode ЖЄ",
        ["empty"] = string.Empty,
        ["ten thousand characters"] = string.Concat(Enumerable.Repeat("ab\"\\\n\u0001x", 1700))[..10_000],
    };

    internal static readonly IReadOnlyDictionary<string, string> LoneSurrogates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["lone high"] = "a\uD800b",
        ["lone low"] = "a\uDC00b",
        ["lone high at the end"] = "ab\uD83D",
        ["lone low at the start"] = "\uDE00ab",
        ["two highs then a pair"] = "\uD83D\uD83D\uDE00",
        ["a low then a high"] = "\uDE00\uD83D",
        ["a pair kept beside a lone high"] = "\uD83D\uDE00\uD83D",
    };

    private static readonly UTF8Encoding Strict = new(false, true);

    public static TheoryData<string> CaseNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Cases.Keys) data.Add(name);
        return data;
    }

    public static TheoryData<string> LoneSurrogateNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in LoneSurrogates.Keys) data.Add(name);
        return data;
    }

    internal static string Replaced(string text)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(text[i]).Append(text[i + 1]);
                i++;
            }
            else builder.Append(char.IsSurrogate(text[i]) ? '\uFFFD' : text[i]);
        }

        return builder.ToString();
    }

    [Theory(DisplayName = "[SEC][UC-024] the first-error body parses as one object whose only member decodes back to the message")]
    [MemberData(nameof(CaseNames))]
    public void The_body_parses_and_round_trips(string name)
    {
        var message = Cases[name];

        var body = ValidationResponse.ErrorBody(message);

        using var document = JsonDocument.Parse(Strict.GetBytes(body));
        var members = document.RootElement.EnumerateObject().ToArray();
        var member = Assert.Single(members);
        Assert.Equal("error", member.Name);
        Assert.Equal(message, member.Value.GetString());
    }

    [Theory(DisplayName = "[SEC][UC-024] a lone surrogate is written as U+FFFD and every other character, a paired surrogate included, is kept")]
    [MemberData(nameof(LoneSurrogateNames))]
    public void A_lone_surrogate_becomes_the_replacement_character(string name)
    {
        var message = LoneSurrogates[name];

        var body = ValidationResponse.ErrorBody(message);

        using var document = JsonDocument.Parse(Strict.GetBytes(body));
        var member = Assert.Single(document.RootElement.EnumerateObject().ToArray());
        Assert.Equal("error", member.Name);
        Assert.Equal(Replaced(message), member.Value.GetString());
        Assert.NotEqual(message, member.Value.GetString());
    }

    [Theory(DisplayName = "[SEC][UC-024] the bytes of the body are exactly the escaped text, and a message without a special character keeps today's bytes")]
    [InlineData("Name is required", "{\"error\":\"Name is required\"}")]
    [InlineData("", "{\"error\":\"\"}")]
    [InlineData("say \"no\"", "{\"error\":\"say \\\"no\\\"\"}")]
    [InlineData("a\\b", "{\"error\":\"a\\\\b\"}")]
    [InlineData("a\nb", "{\"error\":\"a\\u000ab\"}")]
    [InlineData("a\rb", "{\"error\":\"a\\u000db\"}")]
    [InlineData("a\tb", "{\"error\":\"a\\u0009b\"}")]
    [InlineData("a\u0000b", "{\"error\":\"a\\u0000b\"}")]
    [InlineData("a\u001Fb", "{\"error\":\"a\\u001fb\"}")]
    [InlineData("a b\u007Fc", "{\"error\":\"a b\u007Fc\"}")]
    [InlineData("a\u2028b", "{\"error\":\"a\u2028b\"}")]
    [InlineData("\",\"x\":\"", "{\"error\":\"\\\",\\\"x\\\":\\\"\"}")]
    [InlineData("ok \uD83D\uDE00", "{\"error\":\"ok \uD83D\uDE00\"}")]
    public void The_body_has_the_pinned_bytes(string message, string expected)
    {
        Assert.Equal(expected, ValidationResponse.ErrorBody(message));
    }

    [Fact(DisplayName = "[SEC][UC-024] a lone high and a lone low surrogate are each written as the one character U+FFFD")]
    public void The_lone_surrogate_bytes_are_pinned()
    {
        Assert.Equal("{\"error\":\"a\uFFFDb\"}", ValidationResponse.ErrorBody("a\uD800b"));
        Assert.Equal("{\"error\":\"a\uFFFDb\"}", ValidationResponse.ErrorBody("a\uDC00b"));
    }

    [Theory(DisplayName = "[SEC][UC-024] the body holds no control character and encodes to UTF-8 without a replacement, whatever the message")]
    [MemberData(nameof(CaseNames))]
    public void The_body_holds_no_raw_control_character(string name)
    {
        var body = ValidationResponse.ErrorBody(Cases[name]);

        Assert.All(body, c => Assert.True(c >= ' '));
        Assert.Equal(body, Strict.GetString(Strict.GetBytes(body)));
    }

    [Theory(DisplayName = "[SEC][UC-024] the body of a message with a lone surrogate encodes to valid UTF-8")]
    [MemberData(nameof(LoneSurrogateNames))]
    public void A_lone_surrogate_never_reaches_the_encoder(string name)
    {
        var body = ValidationResponse.ErrorBody(LoneSurrogates[name]);

        Assert.Equal(body, Strict.GetString(Strict.GetBytes(body)));
    }

    [Fact(DisplayName = "[SEC][UC-024] a JSON fragment in the message cannot add a member to the body")]
    public void A_json_fragment_stays_inside_the_string()
    {
        var body = ValidationResponse.ErrorBody("\",\"x\":\"y");

        using var document = JsonDocument.Parse(body);
        Assert.Equal(["error"], document.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.False(document.RootElement.TryGetProperty("x", out _));
    }

    [Fact(DisplayName = "[SEC][UC-024] a missing message is refused, not written as an empty one")]
    public void A_null_message_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => ValidationResponse.ErrorBody(null!));
    }
}
