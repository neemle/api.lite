// Reviewer-authored test, admitted unchanged. Provenance: item APIL-219, pass FULL, round 1.
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Apil219ChainLookupTests
{
    private static MethodDeclarationSyntax? StepOf()
    {
        var file = LibraryTree.Path(
            "src", "Neemle.ApiLite.Generator",
            "McpToolGenerator.Access.cs");

        return GeneratorCompileHarness.Parse(File.ReadAllText(file))
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .SingleOrDefault(m => m.Identifier.ValueText == "StepOf");
    }

    [Fact]
    public void Parent_local_lookup_does_not_repeat_a_linear_search()
    {
        var lookup = StepOf();
        if (lookup is null) return;

        Assert.DoesNotContain(
            lookup.DescendantNodes()
                .OfType<InvocationExpressionSyntax>(),
            invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == "FindIndex");
    }

    [Fact]
    public void Parent_local_lookup_does_not_copy_the_chain()
    {
        var lookup = StepOf();
        if (lookup is null) return;

        Assert.DoesNotContain(
            lookup.DescendantNodes()
                .OfType<InvocationExpressionSyntax>(),
            invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == "ToList");
    }
}
