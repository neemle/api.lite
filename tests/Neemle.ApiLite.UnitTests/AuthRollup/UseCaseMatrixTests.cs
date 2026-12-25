using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UseCaseMatrixTests
{
    private const string Project = "tests/Neemle.ApiLite.UnitTests";

    private static readonly Regex Prefixed = new(@"\A\[SEC\]\[UC-0\d\d\]", RegexOptions.None, TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[APIL-160 AC1] every security-tagged test of the APIL-73 test folders starts with its use case")]
    public void Every_security_test_names_its_use_case()
    {
        var unprefixed = SecurityNames().Where(name => !Prefixed.IsMatch(name)).ToArray();

        Assert.Equal(Array.Empty<string>(), unprefixed);
    }

    [Theory(DisplayName = "[APIL-160 AC1] each use case of APIL-73 has a security-tagged test")]
    [InlineData("UC-029")]
    [InlineData("UC-030")]
    [InlineData("UC-031")]
    [InlineData("UC-032")]
    [InlineData("UC-033")]
    [InlineData("UC-034")]
    public void Each_use_case_has_a_security_test(string useCase) =>
        Assert.Contains(SecurityNames(), name => name.StartsWith($"[SEC][{useCase}]", StringComparison.Ordinal));

    private static string[] SecurityNames()
    {
        var types = typeof(UseCaseMatrixTests).Assembly.GetTypes().ToLookup(type => type.FullName!, StringComparer.Ordinal);
        return
        [
            .. Directory.EnumerateDirectories(Path.Combine(LibraryTree.Root, Project))
                .Where(folder => Covered(Path.GetFileName(folder)))
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                .SelectMany(Declared)
                .Distinct(StringComparer.Ordinal)
                .SelectMany(name => types[name])
                .SelectMany(type => type.GetMethods())
                .SelectMany(method => method.GetCustomAttributes<FactAttribute>())
                .Select(fact => fact.DisplayName ?? "")
                .Where(name => name.Contains("[SEC]", StringComparison.Ordinal)),
        ];
    }

    // The full name of every class the file declares, as reflection writes it: two classes of one simple name stay apart,
    // and a class written inside a string is no declaration.
    private static IEnumerable<string> Declared(string file) =>
        CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Select(FullName);

    private static string FullName(ClassDeclarationSyntax declared)
    {
        var name = Named(declared);
        foreach (var outer in declared.Ancestors())
        {
            if (outer is TypeDeclarationSyntax type) name = Named(type) + "+" + name;
            if (outer is BaseNamespaceDeclarationSyntax space)
                name = string.Join(".", space.Name.DescendantNodesAndSelf().OfType<SimpleNameSyntax>()
                    .Select(part => part.Identifier.ValueText)) + "." + name;
        }

        return name;
    }

    private static string Named(TypeDeclarationSyntax type) =>
        type.Arity == 0 ? type.Identifier.ValueText : type.Identifier.ValueText + "`" + type.Arity;

    private static bool Covered(string folder) =>
        folder.StartsWith("Auth", StringComparison.Ordinal) || folder is "OpenApiValidity" or "CurrentUserIdentifier";
}
