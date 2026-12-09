using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthChallengeInjectionTests
{
    private static readonly string[] Parameters = ["Realm", "Error", "ErrorDescription", "Scope", "ResourceMetadata"];

    public static TheoryData<string, string> Refused()
    {
        var data = new TheoryData<string, string>();
        string[] bad =
        [
            "a\rb", "a\nb", "a\r\nSet-Cookie: x=y", "\n", "a\"b", "\"", "a\\", "\\", "a\\\\\"b", "a\0b", "a\tb",
            "a\u007fb", "a\u001fb", "café", "", " ", "\t",
        ];
        string[] outside = ["\u0080", "\u0085", "\u009f", "\u00ff", "\u0100", "\u2028", "\u00e9"];
        foreach (var parameter in Parameters)
        {
            foreach (var value in bad.Concat(outside.SelectMany(Placed)))
            {
                data.Add(parameter, value);
            }
        }

        return data;
    }

    private static string[] Placed(string c) => [c, "a" + c, c + "b", "a" + c + "b"];

    public static TheoryData<string, string> Accepted()
    {
        var data = new TheoryData<string, string>();
        string[] good =
        [
            "a\\\"b", "a\\\\b", "read write", "https://api.example/m?x=1&y=2", "a'b", "a,b", "~", "a~b", "!",
        ];
        foreach (var parameter in Parameters)
        {
            foreach (var value in good)
            {
                data.Add(parameter, value);
            }
        }

        return data;
    }

    private static AuthChallenge Build(string parameter, string value) => parameter switch
    {
        "Realm" => new AuthChallenge("Bearer") { Realm = value },
        "Error" => new AuthChallenge("Bearer") { Error = value },
        "ErrorDescription" => new AuthChallenge("Bearer") { ErrorDescription = value },
        "Scope" => new AuthChallenge("Bearer") { Scope = value },
        _ => new AuthChallenge("Bearer") { ResourceMetadata = value },
    };

    [Theory(DisplayName = "[SEC][UC-033] a parameter with CR, LF, a character outside printable ASCII, an unescaped "
        + "quote, a trailing backslash or no text is refused with ArgumentException")]
    [MemberData(nameof(Refused))]
    public void A_parameter_that_could_split_or_close_the_header_is_refused(string parameter, string value)
    {
        Assert.Throws<ArgumentException>(() => Build(parameter, value));
    }

    [Theory(DisplayName = "[SEC][UC-033] a parameter with an escaped quote, an escaped backslash or plain text is "
        + "accepted and the header stays on one line")]
    [MemberData(nameof(Accepted))]
    public void A_parameter_with_only_escaped_specials_is_accepted_on_one_line(string parameter, string value)
    {
        var rendered = Build(parameter, value).Render();

        Assert.DoesNotContain('\r', rendered);
        Assert.DoesNotContain('\n', rendered);
        Assert.EndsWith("\"", rendered);
        Assert.Contains(value, rendered);
    }

    [Theory(DisplayName = "[SEC][UC-033] a scheme that is not an HTTP token is refused with ArgumentException")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Bear er")]
    [InlineData("Bearer\r\nX: y")]
    [InlineData("Bea\"rer")]
    [InlineData("Bearer,")]
    [InlineData("Bearer;")]
    [InlineData("Be(arer")]
    [InlineData("Béarer")]
    public void A_scheme_that_is_not_a_token_is_refused(string scheme)
    {
        Assert.Throws<ArgumentException>(() => new AuthChallenge(scheme));
    }

    [Fact(DisplayName = "[SEC][UC-033] a null scheme is refused")]
    public void A_null_scheme_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => new AuthChallenge(null!));
    }

    [Theory(DisplayName = "[SEC][UC-033] a scheme of any RFC 7230 token symbol is accepted")]
    [InlineData("Bearer")]
    [InlineData("bearer")]
    [InlineData("X-Custom_1.0")]
    [InlineData("a!#$%&'*+-.^_`|~9")]
    public void A_token_scheme_is_accepted(string scheme)
    {
        Assert.Equal(scheme, new AuthChallenge(scheme).Render());
    }

    [Fact(DisplayName = "[SEC][UC-033] the refusal names the parameter that was refused")]
    public void The_refusal_names_the_parameter()
    {
        var error = Assert.Throws<ArgumentException>(() => new AuthChallenge("Bearer") { Scope = "a\"b" });

        Assert.Equal("Scope", error.ParamName);
        Assert.DoesNotContain("a\"b", error.Message);
    }
}
