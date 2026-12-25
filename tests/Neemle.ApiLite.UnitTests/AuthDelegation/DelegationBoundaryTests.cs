using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DelegationBoundaryTests
{
    private const string Folder = "src/Neemle.ApiLite.Runtime/Auth/AspNetDelegation";

    [Fact(DisplayName = "[UC-031] no project, property or lock file references a Microsoft.AspNetCore.Authentication "
        + "package")]
    public void No_handler_package_is_referenced()
    {
        var files = new[] { "src", "tests", "demo", "scripts" }
            .SelectMany(folder => Sources(folder, "*.csproj", "*.props", "*.targets", "packages.lock.json"))
            .Concat(Directory.EnumerateFiles(LibraryTree.Root, "*.props"))
            .ToArray();
        var reference = new Regex(
            """(Include="|^\s*")Microsoft\.AspNetCore\.Authentication(\.[A-Za-z]+)*("|/)""",
            RegexOptions.Multiline, TimeSpan.FromSeconds(10));

        Assert.True(files.Length > 10);
        Assert.Matches(reference, "<PackageReference Include=\"Microsoft.AspNetCore.Authentication.JwtBearer\" />");
        Assert.Matches(reference, "      \"Microsoft.AspNetCore.Authentication.OpenIdConnect\": {");
        Assert.DoesNotContain(files, file => reference.IsMatch(File.ReadAllText(file)));
    }

    [Fact(DisplayName = "[UC-031] the files of the adapter and of its tests use none of the vocabulary the leaf "
        + "forbids")]
    public void No_forbidden_word_in_the_new_files()
    {
        string[] entries =
        [
            Folder, "tests/Neemle.ApiLite.UnitTests/AuthDelegation",
            "tests/Neemle.ApiLite.IntegrationTests/AuthDelegation",
            "tests/Shared/AuthFixtures/FakeSchemeHandler.cs", "tests/Shared/AuthFixtures/FakeSchemeScripts.cs",
            "tests/Shared/AuthFixtures/FakeNullPrincipalService.cs",
            "tests/Shared/AuthFixtures/DelegationFixture.cs", "tests/Shared/AuthFixtures/LoopbackClients.cs",
            "tests/Shared/AuthFixtures/McpCallBody.cs",
        ];

        Assert.True(VocabularyAudit.Files(LibraryTree.Root, entries).Length >= 17);
        Assert.Empty(VocabularyAudit.InTree(LibraryTree.Root, entries));
    }

    [Theory(DisplayName = "[SEC][UC-031] the XML documentation of AspNetAuthenticationProvider states the subject "
        + "limit and its remedy, the default-scheme limit and how to avoid it, and the blocking limit")]
    [InlineData("An MCP tool that needs a user parses it as a GUID")]
    [InlineData("with a bad-request tool error before anything runs and without asking <c>IAuthorizer</c>")]
    [InlineData("An endpoint that needs the current user as a GUID answers 400 to any other subject")]
    [InlineData("in a host that binds no <c>ApiLiteActorEnter</c>")]
    [InlineData("every authenticated endpoint needs a GUID subject, for the actor scope takes one")]
    [InlineData("<c>[CurrentUser]</c> and the model gates on REST need a GUID subject too")]
    [InlineData("points <see cref=\"AspNetDelegationOptions.SubjectClaim\"/> at a claim holding the user's GUID")]
    [InlineData("registered scheme while the automatic default is not disabled")]
    [InlineData("(500 by default), not 401; <c>ProviderTimeout</c> does not bound that call")]
    [InlineData("a late success is accepted")]
    [InlineData("do not make the delegated scheme the default authenticate scheme")]
    [InlineData("when the default authenticate scheme forwards to the delegated scheme, or the delegated scheme "
        + "forwards to the default")]
    [InlineData("through a chain of forwards, and when both forward to a third scheme")]
    [InlineData("a handler that blocks its thread is not interrupted by <c>ProviderTimeout</c>")]
    [InlineData("a result it gives at or after the bound is then refused with 401")]
    public void The_limits_are_documented_on_the_type(string statement)
    {
        var source = File.ReadAllLines(Path.Combine(LibraryTree.Root, Folder, "AspNetAuthenticationProvider.cs"));
        var documentation = string.Join(' ', source
            .TakeWhile(line => !line.StartsWith("public sealed class", StringComparison.Ordinal))
            .Where(line => line.StartsWith("///", StringComparison.Ordinal))
            .Select(line => line[3..].Trim()));

        Assert.Contains(statement, documentation, StringComparison.Ordinal);
    }

    private static IEnumerable<string> Sources(string folder, params string[] patterns) =>
        patterns.SelectMany(pattern => Directory.EnumerateFiles(
                Path.Combine(LibraryTree.Root, folder), pattern, SearchOption.AllDirectories))
            .Select(file => file.Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal)
                && !file.Contains("/bin/", StringComparison.Ordinal));
}
