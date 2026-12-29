using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221 AC1: Bindable takes an argument's marks from the plan. The plan decides them with the same readers, so no
// wrapper tells a mark from the plan and one from a binder apart; the source does.
[Trait("Layer", "Unit")]
public sealed class PlanConsumptionTests
{
    [Fact(DisplayName = "[APIL-221] AC1 Bindable reads no mark from a binder and asks for no reader by type alone")]
    public void Bindable_reads_the_marks_of_the_plan()
    {
        var path = LibraryTree.Path("src", "Neemle.ApiLite.Generator", "McpToolGenerator.cs");
        var bindable = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
            .DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Single(x => x.Identifier.ValueText == "Bindable");
        var reads = bindable.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Select(x => x.ToString()).ToArray();
        var names = bindable.DescendantTokens().Where(x => x.IsKind(SyntaxKind.IdentifierToken))
            .Select(x => x.ValueText).ToArray();

        Assert.Contains("mark.Required", reads);
        Assert.Contains("mark.Nullable", reads);
        Assert.Contains("ReadingOf", names);
        Assert.DoesNotContain("Optional", names);
        Assert.DoesNotContain("BinderFor", names);
    }
}
