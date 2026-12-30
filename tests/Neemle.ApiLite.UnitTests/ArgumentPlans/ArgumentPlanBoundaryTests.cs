using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ArgumentPlanBoundaryTests
{
    private static readonly HashSet<string> OptionReaders =
    [
        "AttributeData", "ConstructorArguments", "GetAttributes", "McpToolAttribute", "Named", "NamedArguments",
        "RefusalsOf", "ToolAttribute",
    ];

    [Fact(DisplayName = "[APIL-220] AC1 two reads of an action, from two compilations, are equal values")]
    public void The_plan_is_a_value()
    {
        var first = ArgumentPlanFixture.Read(ArgumentPlanFixture.Compile(), "Body");
        var second = ArgumentPlanFixture.Read(ArgumentPlanFixture.Compile(), "Body");

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, ArgumentPlanFixture.Read(ArgumentPlanFixture.Compile(), "Scalars"));
    }

    [Fact(DisplayName = "[APIL-220] AC1 every [McpTool] option on an action leaves its plan as it is without the "
        + "attribute")]
    public void The_tool_options_are_not_read()
    {
        var compilation = ArgumentPlanFixture.Compile();

        Assert.Equal(
            ArgumentPlanFixture.Read(compilation, "Bare"), ArgumentPlanFixture.Read(compilation, "Declared"));
    }

    [Fact(DisplayName = "[APIL-220] AC1 the plan's source names no alias, hint, mask or [McpTool] option")]
    public void The_source_names_no_tool_option()
    {
        var tokens = new[] { "ArgumentPlan.cs", "McpToolGenerator.Plan.cs" }
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(
                    LibraryTree.Path("src", "Neemle.ApiLite.Generator", file)))
                .GetRoot().DescendantTokens())
            .ToArray();
        var names = tokens.Where(x => x.IsKind(SyntaxKind.IdentifierToken)).Select(x => x.ValueText).ToArray();
        var options = typeof(McpToolAttribute).GetProperties().Select(x => x.Name).ToHashSet();

        Assert.Contains("PlanOf", names);
        Assert.DoesNotContain(names, x => OptionReaders.Contains(x));
        Assert.DoesNotContain(names, x => x.Contains("Alias") || x.Contains("Hint") || x.Contains("Mask"));
        Assert.Contains("Arguments", options);
        Assert.DoesNotContain(
            tokens.Where(x => x.IsKind(SyntaxKind.StringLiteralToken)), x => options.Contains(x.ValueText));
    }

    [Fact(DisplayName = "[APIL-220] AC1 no member of the plan is named for a [McpTool] option")]
    public void No_member_is_named_for_an_option()
    {
        const BindingFlags Declared =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var options = typeof(McpToolAttribute).GetProperties().Select(x => x.Name).ToHashSet();
        var members = new[] { typeof(ArgumentPlan), typeof(ArgumentPlan.Entry) }
            .SelectMany(type => type.GetProperties(Declared))
            .Select(x => x.Name);

        // Required is the mark the item asks for, not the option that happens to share its name.
        Assert.Equal(["Required"], members.Where(x => options.Contains(x)));
    }

    [Fact(DisplayName = "[APIL-220] AC1 nothing the plan's types hold is a Roslyn type")]
    public void The_plan_holds_no_symbol()
    {
        var held = new HashSet<Type>();
        Reach(typeof(ArgumentPlan), held);

        Assert.Contains(typeof(ValidationRule), held);
        Assert.Contains(typeof(ApiParamConstant), held);
        Assert.DoesNotContain(typeof(object), held);
        Assert.DoesNotContain(
            held, type => type.Namespace!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));
    }

    // The types of the fields, and of the arguments of a generic type; only the generator's own types are walked into.
    private static void Reach(Type type, HashSet<Type> held)
    {
        if (!held.Add(type)) return;
        foreach (var argument in type.GetGenericArguments()) Reach(argument, held);
        if (type.Assembly != typeof(ArgumentPlan).Assembly) return;
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var field in type.GetFields(Fields)) Reach(field.FieldType, held);
    }
}
