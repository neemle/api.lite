using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class StepOfDeclarationTests
{
    [Fact]
    public void The_mcp_access_emitter_declares_one_step_of_method()
    {
        var file = LibraryTree.Path("src", "Neemle.ApiLite.Generator", "McpToolGenerator.Access.cs");
        var methods = GeneratorCompileHarness.Parse(File.ReadAllText(file))
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>();

        Assert.Single(methods, method => method.Identifier.ValueText == "StepOf");
    }
}
