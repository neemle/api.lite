// Reviewer-authored test, admitted unchanged, later changed to fail where StepOf is not found instead of passing.
// Provenance: item APIL-219, pass FULL, round 2.
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Apil219RemainingLookupTests
{
    [Fact]
    public void Parent_local_naming_does_not_search_the_chain_again()
    {
        var file = LibraryTree.Path(
            "src", "Neemle.ApiLite.Generator",
            "McpToolGenerator.Access.cs");

        var root = GeneratorCompileHarness
            .Parse(File.ReadAllText(file))
            .GetRoot();

        var methods = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .ToArray();

        var source = methods.Single(m =>
            m.Identifier.ValueText == "Source");

        var stepOf = methods.Single(m =>
            m.Identifier.ValueText == "StepOf");

        var repeatsLookup = source.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(i => i.Expression is IdentifierNameSyntax name
                && name.Identifier.ValueText == "StepOf");

        var searchesChain = stepOf.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(i => i.Expression is MemberAccessExpressionSyntax access
                && access.Expression is IdentifierNameSyntax receiver
                && receiver.Identifier.ValueText == "chain"
                && access.Name.Identifier.ValueText
                    is "IndexOf" or "FindIndex");

        Assert.False(
            repeatsLookup && searchesChain,
            "MCP naming callbacks repeat a linear chain search "
            + "for positions already known during parent traversal.");
    }
}
