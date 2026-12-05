using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-9 round 3: the APILITE033 sentence agrees with the number of members a rule is on that the tool never sets:
// "is a member", "it" and "the rule" for one, "are members", "them" and "the rules" for several.
[Trait("Layer", "Unit")]
public sealed class McpUnboundRuleGrammarTests
{
    private static string Source(string shape) => $$"""
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxGrammar
        {
            {{shape}}
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class GrammarController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("grammar.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(Shaped body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ran" }));
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    Task.FromResult<string?>(null);
                public FixtureHost() { }
                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private static string Message(string shape)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpGrammar", Source(shape), GeneratorCompileHarness.ShippedReferences());
        var (_, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return Assert.Single(diagnostics, d => d.Id == "APILITE033").GetMessage();
    }

    [Fact(DisplayName = "APILITE033 for one member the tool never sets is singular throughout")]
    public void One_member_reads_in_the_singular()
    {
        var message = Message("""
            public sealed record Shaped(string Title) { [Required] public string? Note { get; init; } }
            """);

        Assert.Contains("'Note' is a member the tool never sets", message, StringComparison.Ordinal);
        Assert.Contains("a validator that read it would refuse every call", message, StringComparison.Ordinal);
        Assert.Contains(
            "Make it a constructor parameter of the type, or remove the rule and check the value in the action.",
            message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "APILITE033 for several members the tool never sets is plural throughout")]
    [InlineData("""
        public sealed record Shaped(string Title)
        {
            [Required] public string? Note { get; init; }
            [Required] public string? Extra { get; init; }
        }
        """, "'Note', 'Extra' are members the tool never sets")]
    [InlineData("""
        public sealed record Shaped([property: Required] string Title)
        {
            [Required] public string? Note { get; init; }
            [Required] public string? Extra { get; init; }
            [Required] public string? More { get; init; }
        }
        """, "'Note', 'Extra', 'More' are members the tool never sets")]
    public void Several_members_read_in_the_plural(string shape, string named)
    {
        var message = Message(shape);

        Assert.Contains(named, message, StringComparison.Ordinal);
        Assert.Contains("a validator that read them would refuse every call", message, StringComparison.Ordinal);
        Assert.Contains(
            "Make them constructor parameters of the type, or remove the rules and check the values in the action.",
            message, StringComparison.Ordinal);
        Assert.DoesNotContain("is a member", message, StringComparison.Ordinal);
    }
}
