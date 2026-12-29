// Reviewer-authored test: APIL-220, FULL pass, round 2. Its source is unchanged.
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ArgumentPlanValidatorDecisionTests
{
    private const string RepeatedDecision = """
        CallsValidator(shape, compilation)
        """;

    [Fact]
    public void Body_emission_does_not_repeat_the_planned_validator_decision()
    {
        var path = LibraryTree.Path(
            "src", "Neemle.ApiLite.Generator",
            "McpToolGenerator.BodyValidation.cs");
        var tree = GeneratorCompileHarness.Parse(File.ReadAllText(path));
        var method = Assert.Single(
            tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>(),
            candidate => candidate.Identifier.ValueText == "ValidatedBody");
        var repeated = SyntaxFactory.ParseExpression(RepeatedDecision);

        Assert.DoesNotContain(
            method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
            invocation => SyntaxFactory.AreEquivalent(repeated, invocation));
    }
}
