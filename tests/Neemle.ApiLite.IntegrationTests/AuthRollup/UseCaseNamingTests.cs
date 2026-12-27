using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class UseCaseNamingTests
{
    private const string Project = "tests/Neemle.ApiLite.IntegrationTests";

    private static readonly Regex Declared = new(
        @"^[ \t]*(?:public|internal)\s+(?:(?:sealed|static|abstract|partial)\s+)*class\s+(\w+)",
        RegexOptions.Multiline, TimeSpan.FromSeconds(10));

    private static readonly Regex Prefixed = new(@"\A\[SEC\]\[UC-0\d\d\]", RegexOptions.None, TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[APIL-160 AC1] every security-tagged live test of APIL-73 starts with its use case")]
    public void Every_security_test_names_its_use_case()
    {
        var types = typeof(UseCaseNamingTests).Assembly.GetTypes().ToLookup(type => type.Name, StringComparer.Ordinal);
        var names = Directory.EnumerateDirectories(Path.Combine(LibraryTree.Root, Project))
            .Where(folder => Covered(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .SelectMany(file => Declared.Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .SelectMany(name => types[name])
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetCustomAttributes<FactAttribute>())
            .Select(fact => fact.DisplayName ?? "")
            .Where(name => name.Contains("[SEC]", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(names);
        Assert.Equal(Array.Empty<string>(), names.Where(name => !Prefixed.IsMatch(name)).ToArray());
    }

    private static bool Covered(string folder) =>
        folder.StartsWith("Auth", StringComparison.Ordinal) || folder is "OpenApiValidity" or "CurrentUserIdentifier";
}
