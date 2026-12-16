using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedObjectMcpTests
{
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxNestedReport
        {
            public sealed record Address([property: Required] string? City = null);
            public sealed record Bound([property: Required] string Name, [property: Valid] Address? Home = null);
            public sealed record Loose(string Title) { [Valid] public Address? Home { get; init; } }
            __EXTRA__
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class ReportController
            {
                [McpTool("report.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(__PARAMETER__) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ran" }));
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private static string Source(string parameter, string extra = "") =>
        Fixture.Replace("__PARAMETER__", parameter, Ordinal).Replace("__EXTRA__", extra, Ordinal);

    private const string DeadShape = """
        public sealed record Dead(string Title) { [Valid] public Unruled? Home { get; init; } }
        public sealed class Unruled { public string? Note { get; init; } }
        """;

    private static (Diagnostic[] Found, string Text) Generate(string parameter, string extra = "")
    {
        var compilation = GeneratorCompileHarness.Compile(
            "NestedMcpReport", Source(parameter, extra), GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString())
            .Where(tree => !tree.Contains("static class GeneratedValidation", Ordinal)));
        return ([.. run.Diagnostics], text);
    }

    [Fact(DisplayName = "[UC-025] a [Valid] member the tool never sets is APILITE033 at the parameter, and no call")]
    public void A_nested_member_the_tool_does_not_bind_is_reported()
    {
        var (found, text) = Generate("Loose body");

        var report = Assert.Single(found, d => d.Id is "APILITE030" or "APILITE033");
        Assert.Equal("APILITE033", report.Id);
        Assert.Contains("none of the rules on 'Home' is checked", report.GetMessage(), Ordinal);
        Assert.Contains("'Home' is a member the tool never sets", report.GetMessage(), Ordinal);
        Assert.DoesNotContain(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("GeneratedValidation", text, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a nested object an MCP tool would bind is a build error, never a silent skip")]
    public void A_nested_object_member_of_a_tool_body_is_a_build_error()
    {
        var (found, text) = Generate("Bound body");

        var refused = Assert.Single(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("APILITE007", refused.Id);
        Assert.Contains("member 'Home' is FxNestedReport.Address?", refused.GetMessage(), Ordinal);
        Assert.Contains("that type has no binder", refused.GetMessage(), Ordinal);
        Assert.DoesNotContain("GeneratedValidation", text, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a [Valid] member that reaches no rule leaves the shape with no validator")]
    public void A_shape_with_a_refused_edge_has_no_validator()
    {
        var (found, text) = Generate("Dead body", DeadShape);

        Assert.DoesNotContain(found, d => d.Id is "APILITE030" or "APILITE033");
        Assert.Equal("APILITE042", Assert.Single(found, d => d.Severity == DiagnosticSeverity.Error).Id);
        Assert.DoesNotContain("GeneratedValidation", text, Ordinal);
    }
}
