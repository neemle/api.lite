using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class UseCaseNamingTests
{
    private const string Project = "tests/Neemle.ApiLite.IntegrationTests";

    private static readonly Regex Prefixed = new(@"\A\[SEC\]\[UC-0\d\d\]", RegexOptions.None, TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[APIL-160 AC1] every security-tagged live test of APIL-73 starts with its use case")]
    public void Every_security_test_names_its_use_case()
    {
        var types = typeof(UseCaseNamingTests).Assembly.GetTypes().ToLookup(type => type.FullName!, StringComparer.Ordinal);
        var names = Directory.EnumerateDirectories(Path.Combine(LibraryTree.Root, Project))
            .Where(folder => Covered(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .SelectMany(Declared)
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
