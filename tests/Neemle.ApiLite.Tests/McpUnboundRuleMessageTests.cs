using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-9 round 2: a shape with a rule on a bound member and one on an unbound member gets no validator call at all,
// so APILITE033 must not read as if only the unbound rule were unchecked.
[Trait("Layer", "Unit")]
public sealed class McpUnboundRuleMessageTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxMixed
        {
            public sealed record Mixed([property: Required] string Title) { [Required] public string? Note { get; init; } }
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class MixedController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("mixed.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(Mixed body) =>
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

    [Fact(DisplayName = "APILITE033 on a shape with a bound and an unbound rule says the bound rule is unchecked too")]
    public void The_warning_names_every_rule_left_unchecked()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpMixed", Source, GeneratorCompileHarness.ShippedReferences());
        var (output, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var text = string.Concat(output.SyntaxTrees.Select(t => t.ToString())
            .Where(t => !t.Contains("static class GeneratedValidation", StringComparison.Ordinal)));
        Assert.DoesNotContain("GeneratedValidation", text, StringComparison.Ordinal);

        var report = Assert.Single(diagnostics, d => d.Id == "APILITE033");
        Assert.Contains("'Title'", report.GetMessage(), StringComparison.Ordinal);
    }
}
