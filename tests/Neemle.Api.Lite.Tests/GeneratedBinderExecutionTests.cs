using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Neemle.Api.Lite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class GeneratedBinderExecutionTests
{
    private static readonly Guid Item = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Caller = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TokenId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Sprint = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact(DisplayName = "the calling PAT reaches the action through the generated wrapper, not merely into it")]
    public void The_generated_wrapper_hands_the_action_the_authenticated_token()
    {
        var seen = Ok($$"""{"id":"{{Item}}"}""");

        Assert.Contains($"user={Caller}", seen, StringComparison.Ordinal);
        Assert.Contains($"pat={TokenId}", seen, StringComparison.Ordinal);
        Assert.Contains("patName=the calling token", seen, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable REFERENCE argument reaches the action as three states that never collapse")]
    public void A_clearable_reference_keeps_its_three_states_apart()
    {
        var unchanged = State(Ok($$"""{"id":"{{Item}}"}"""), "sprint");
        var cleared = State(Ok($$"""{"id":"{{Item}}","sprintId":""}"""), "sprint");
        var set = State(Ok($$"""{"id":"{{Item}}","sprintId":"{{Sprint}}"}"""), "sprint");

        Assert.Equal(3, new HashSet<string>(StringComparer.Ordinal) { unchanged, cleared, set }.Count);
        Assert.Equal("Unchanged:", unchanged);
        Assert.Equal("Cleared:", cleared);
        Assert.Equal($"Set:{Sprint}", set);
    }

    [Fact(DisplayName = "a clearable INTEGER argument reaches the action as three states that never collapse")]
    public void A_clearable_integer_keeps_its_three_states_apart()
    {
        var unchanged = State(Ok($$"""{"id":"{{Item}}"}"""), "points");
        var cleared = State(Ok($$"""{"id":"{{Item}}","storyPoints":""}"""), "points");
        var set = State(Ok($$"""{"id":"{{Item}}","storyPoints":8}"""), "points");

        Assert.Equal(3, new HashSet<string>(StringComparer.Ordinal) { unchanged, cleared, set }.Count);
        Assert.Equal("Unchanged:", unchanged);
        Assert.Equal("Cleared:", cleared);
        Assert.Equal("Set:8", set);
    }

    [Fact(DisplayName = "a clearable inside a BODY SHAPE keeps its three states too — the shape a migrated update uses")]
    public void A_clearable_inside_a_body_shape_keeps_its_three_states_apart()
    {
        var unchanged = State(Ok($$"""{"id":"{{Item}}"}"""), "milestone");
        var cleared = State(Ok($$"""{"id":"{{Item}}","milestoneId":""}"""), "milestone");
        var set = State(Ok($$"""{"id":"{{Item}}","milestoneId":"{{Sprint}}"}"""), "milestone");

        Assert.Equal(3, new HashSet<string>(StringComparer.Ordinal) { unchanged, cleared, set }.Count);
        Assert.Equal("Unchanged:", unchanged);
        Assert.Equal("Cleared:", cleared);
        Assert.Equal($"Set:{Sprint}", set);
    }

    [Fact(DisplayName = "an explicit JSON null on a clearable means UNCHANGED, exactly as omitting it does")]
    public void An_explicit_null_leaves_a_clearable_unchanged()
    {
        Assert.Equal("Unchanged:", State(Ok($$"""{"id":"{{Item}}","sprintId":null}"""), "sprint"));
        Assert.Equal("Unchanged:", State(Ok($$"""{"id":"{{Item}}","storyPoints":null}"""), "points"));
    }

    [Fact(DisplayName = "a clearable that can be read as none of its three answers is REFUSED, never silently dropped")]
    public void An_unreadable_clearable_is_refused_in_the_binders_own_wording()
    {
        var refusal = Error($$"""{"id":"{{Item}}","sprintId":"not-a-uuid"}""");

        Assert.Contains("sprintId", refusal, StringComparison.Ordinal);
        Assert.Contains("CLEAR", refusal, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("Thing not found or access denied", refusal, StringComparison.Ordinal);

        var points = Error($$"""{"id":"{{Item}}","storyPoints":"eight"}""");
        Assert.Contains("storyPoints", points, StringComparison.Ordinal);
        Assert.Contains("CLEAR", points, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the wrapper's refusal stops the call: an unreadable clearable never reaches the action")]
    public void A_refused_clearable_never_reaches_the_action()
    {
        var before = Calls();
        Error($$"""{"id":"{{Item}}","sprintId":"not-a-uuid"}""");

        Assert.Equal(before, Calls());
    }

    private static string State(string seen, string label)
    {
        var marker = label + "=";
        var start = seen.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{label}' was not reported by the action at all: {seen}");
        start += marker.Length;
        var end = seen.IndexOf('|', start);
        return end < 0 ? seen[start..] : seen[start..end];
    }

    private static string Ok(string argumentsJson)
    {
        var wire = Call(argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Error(string argumentsJson)
    {
        var wire = Call(argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            $"expected a refusal, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static int Calls() => (int)Compiled.Value.Controller.GetField("Calls")!.GetValue(null)!;

    private static string Call(string argumentsJson)
    {
        var compiled = Compiled.Value;
        using var doc = JsonDocument.Parse(argumentsJson);

        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(compiled.Host)!;
        var run = compiled.Host.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;

        var invoked = run.Invoke(host, ["thing.update", null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>,
            "the generated dispatcher did not route 'thing.update' to a wrapper at all");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private static readonly Lazy<(Type Host, Type Controller)> Compiled = new(Build, isThreadSafe: true);

    private static (Type Host, Type Controller) Build()
    {
        var (withWrappers, produced, _) = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("FxExec", Fixture, GeneratorCompileHarness.ShippedReferences(), uniqueName: false),
            new McpToolGenerator());

        Assert.True(produced.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generator refused this fixture, so nothing below could execute: "
            + string.Join(" | ", produced.Select(d => d.Id + ":" + d.GetMessage())));

        using var image = new MemoryStream();
        var emitted = withWrappers.Emit(image);
        Assert.True(emitted.Success,
            "the fixture and its GENERATED wrapper did not compile together, so the wrapper under test is not "
            + "runnable code: "
            + string.Join(" | ", emitted.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));

        var assembly = Assembly.Load(image.ToArray());
        return (assembly.GetType("FxExec.FixtureHost")!, assembly.GetType("FxExec.ThingController")!);
    }

    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.Api.Lite;

        namespace FxExec
        {
            public sealed class Thing
            {
                public Guid Id { get; set; }
                public string Seen { get; set; } = "";
            }

            public sealed record ThingPatch(Clearable<Guid> MilestoneId);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Seen;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                public static int Calls;

                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Update(
                    [CurrentUser] Guid userId,
                    [CurrentPat] Pat pat,
                    Guid id,
                    Clearable<Guid> sprintId,
                    Clearable<int> storyPoints,
                    ThingPatch patch)
                {
                    Calls++;
                    var seen =
                        "user=" + userId
                        + "|pat=" + pat.Id
                        + "|patName=" + pat.Name
                        + "|sprint=" + sprintId.State + ":" + sprintId.Value
                        + "|points=" + storyPoints.State + ":" + storyPoints.Value
                        + "|milestone=" + patch.MilestoneId.State + ":" + patch.MilestoneId.Value;
                    return Task.FromResult(Outcome<Thing>.Ok(new Thing { Id = id, Seen = seen }));
                }
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.Api.Lite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(
                    string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, scope, pat, id, userId, arguments);

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
