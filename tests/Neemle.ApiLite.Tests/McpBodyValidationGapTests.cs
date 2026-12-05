using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpBodyValidationGapTests
{
    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact(DisplayName = "a shape whose rule sits on a non-positional property still runs the action on a valid call")]
    public void A_rule_on_a_non_positional_member_does_not_brick_the_tool()
    {
        using var doc = JsonDocument.Parse(Call("gap.note", """{"title":"t"}"""));
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out _), $"tool refuses every call: {doc.RootElement}");
    }

    [Fact(DisplayName = "an MCP shape with rules that gets no validator is reported, as REST reports APILITE030")]
    public void An_unvalidatable_shape_with_rules_is_reported()
    {
        Assert.Contains(Built.Value.Diagnostics, d => d.Id == "APILITE030");
    }

    private static string Call(string tool, string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var pat = new Pat { Id = Guid.NewGuid(), UserId = Caller, Name = "t" };
        var host = Activator.CreateInstance(Built.Value.Host)!;
        var run = Built.Value.Host.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        return ((Task<string>)run.Invoke(host, [tool, null, pat, "1", Caller, doc.RootElement])!).GetAwaiter().GetResult();
    }

    private static readonly Lazy<(Type Host, Diagnostic[] Diagnostics)> Built = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile("McpGap", Source, GeneratorCompileHarness.ShippedReferences());
        var (output, diagnostics, _) = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        using var image = new MemoryStream();
        Assert.True(output.Emit(image).Success);
        return (Assembly.Load(image.ToArray()).GetType("FxGap.FixtureHost")!, diagnostics.ToArray());
    });

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace FxGap
        {
            public sealed record Noted(string Title) { [Required] public string? Note { get; init; } }
            public sealed record Boxed<T>([property: Required] string Name);
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class GapController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("gap.note", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Note(Noted body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "note=" + body.Title }));
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("gap.boxed", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Boxed(Boxed<int> body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "boxed=" + body.Name }));
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) => Task.FromResult<string?>(null);
                public FixtureHost() { }
                public Task Audit(Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public Task<string>? Run(string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);
                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                    { ("other.tool", "x", [new Arg("id", "string", true)]) };
            }
        }
        """;
}
