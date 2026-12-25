using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 FULL round 1 (A02): an anonymous caller of a private tool learns nothing from an argument error. The host
// refuses before it reads the arguments; the rest of the callers keep today's answers.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpAuthenticationBeforeShapeTests
{
    private const string Bad = """{"unknownArgument":true}""";

    [Theory(DisplayName = "[SEC][APIL-27][A02] an anonymous, empty, malformed or Guid.Empty caller of every kind of "
        + "private tool is refused before its arguments are checked")]
    [InlineData("mixed.auth")]
    [InlineData("mixed.perm")]
    [InlineData("mixed.current")]
    [InlineData("class.a")]
    [InlineData("tenant.perm")]
    [InlineData("role.owner")]
    public void An_anonymous_caller_of_a_private_tool_learns_nothing_from_the_arguments(string tool)
    {
        foreach (var (caller, text, kind) in new (string?, string, string)[]
        {
            (null, "Unauthorized", "forbidden"), ("", CurrentUserRefusal.Text, "validation"),
            ("not-a-guid", CurrentUserRefusal.Text, "validation"),
            ("00000000-0000-0000-0000-000000000000", "Unauthorized", "forbidden"),
        })
        {
            Reset();

            var answer = CallOn(DeclaredFixture, tool, Bad, caller);

            Assert.True(answer.IsError, answer.Wire);
            Assert.Equal(text, answer.Text);
            Assert.Equal(kind, answer.Kind);
            Assert.Empty(Order);
            Assert.Equal(0, Ran);
        }
    }

    [Theory(DisplayName = "[SEC][APIL-27][A02] an authenticated caller of a private tool, and any caller of a public "
        + "one, still get the argument error")]
    [InlineData("mixed.auth", "11111111-1111-1111-1111-111111111111")]
    [InlineData("mixed.public", null)]
    [InlineData("open.ping", null)]
    [InlineData("access.public", null)]
    public void Everyone_else_still_gets_the_argument_error(string tool, string? caller)
    {
        Reset();

        var answer = CallOn(DeclaredFixture, tool, Bad, caller);

        Assert.True(answer.IsError, answer.Wire);
        Assert.StartsWith("Unknown argument", answer.Text, StringComparison.Ordinal);
        Assert.Equal("validation", answer.Kind);
        Assert.Equal(0, Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][A02] the generated host names exactly the private tools, and a tool declared "
        + "private in no way is not named")]
    public void The_generated_host_names_the_private_tools()
    {
        var text = RequiresAuthenticationOf(DeclaredFixture.RegistrationText);

        foreach (var tool in new[] { "mixed.auth", "mixed.perm", "mixed.current", "class.a", "tenant.perm" })
            Assert.Contains($"\"{tool}\"", text, StringComparison.Ordinal);
        foreach (var tool in new[] { "mixed.public", "open.ping", "access.public" })
            Assert.DoesNotContain($"\"{tool}\"", text, StringComparison.Ordinal);
    }

    private static string RequiresAuthenticationOf(string registration)
    {
        const string member = "RequiresAuthentication(";
        var at = registration.IndexOf(member, StringComparison.Ordinal);
        Assert.True(at >= 0, "the generated host declares no " + member);
        return registration[at..registration.IndexOf(';', at)];
    }
}
