// Reviewer-authored test: APIL-220, FULL pass, round 1. Three changes to its source: how it finds the repository
// file (a Release build maps source paths, so the caller's file path is not the checkout); the
// `using System.Runtime.CompilerServices;` that only the old lookup needed is dropped; and
// `#pragma warning disable xUnit2031` is added for the strict build.
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

#pragma warning disable xUnit2031 // the reviewer's assertion, kept as written

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ArgumentPlanLookupTests
{
    private const string Lookup = """
        fields.First(x => x.Name == member.Member)
        """;

    [Theory]
    [InlineData("McpToolGenerator.cs", "Build")]
    [InlineData("McpToolGenerator.BodyValidation.cs", "MarkedSent")]
    public void Planned_members_do_not_rescan_the_positional_fields(
        string file, string method)
    {
        var path = GeneratorFile(file);
        var tree = GeneratorCompileHarness.Parse(File.ReadAllText(path));
        var declaration = Assert.Single(tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(x => x.Identifier.ValueText == method));
        var lookup = SyntaxFactory.ParseExpression(Lookup);

        Assert.DoesNotContain(
            declaration.DescendantNodes().OfType<InvocationExpressionSyntax>(),
            invocation => SyntaxFactory.AreEquivalent(lookup, invocation));
    }

    private static string GeneratorFile(string file) =>
        LibraryTree.Path("src", "Neemle.ApiLite.Generator", file);
}
