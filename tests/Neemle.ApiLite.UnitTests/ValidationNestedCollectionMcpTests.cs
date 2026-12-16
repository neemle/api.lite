using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionMcpTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxCollectionReport
        {
            public sealed record Item([property: Required] string? Name = null);
            public sealed record Basket([property: Valid] __MEMBER__ Items);
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class ReportController
            {
                [McpTool("report.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(Basket body) =>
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

    private static (Diagnostic[] Found, string Text) Generate(string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpReport", Fixture.Replace("__MEMBER__", member, Ordinal),
            GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));
        return ([.. run.Diagnostics], text);
    }

    [Theory(DisplayName = "[UC-025] a list of shapes an MCP tool binds is validated, element by element")]
    [InlineData("IReadOnlyList<Item>")]
    [InlineData("List<Item>")]
    public void A_list_of_shapes_is_bound_and_checked(string member)
    {
        var (found, text) = Generate(member);

        Assert.DoesNotContain(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(found, d => d.Id is "APILITE030" or "APILITE033");
        Assert.Contains("GeneratedValidation.Validate(", text, Ordinal);
        Assert.Contains("__validAt", text, Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] a collection type the MCP binder does not bind is a build error, never a "
                          + "silent skip")]
    [InlineData("Item[]")]
    [InlineData("IReadOnlyCollection<Item>")]
    public void A_collection_the_binder_does_not_bind_is_a_build_error(string member)
    {
        var (found, text) = Generate(member);

        var refused = Assert.Single(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("APILITE007", refused.Id);
        Assert.Contains("that type has no binder", refused.GetMessage(), Ordinal);
        Assert.DoesNotContain("GeneratedValidation.Validate(", text, Ordinal);
    }
}
