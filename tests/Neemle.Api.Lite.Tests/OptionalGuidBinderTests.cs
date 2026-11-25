using System;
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

public class OptionalGuidBinderTests
{
    private static readonly Guid Item = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Caller = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TokenId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Sprint = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string Own = "sprintId must be a GUID or an empty string to clear";

    [Fact(DisplayName = "an optional Guid whose tool declares what a bad value is told binds through the reader that can refuse")]
    public void A_declared_refusal_makes_an_optional_guid_read_strictly()
    {
        var body = Wrapper(Emit(), "ThingUpdateTool");

        Assert.Contains("global::Neemle.Api.Lite.McpArgs.TryGuid(__a, \"sprintId\", out var", body, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Neemle.Api.Lite.McpArgs.GidN(__a, \"sprintId\")", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional Guid whose tool declares nothing keeps the reading every other tool already has")]
    public void An_undeclared_optional_guid_keeps_the_collapsing_reader()
    {
        var body = Wrapper(EmitOf(FixtureSource("", "")), "ThingUpdateTool");

        Assert.Contains("global::Neemle.Api.Lite.McpArgs.GidN(__a, \"sprintId\")", body, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Neemle.Api.Lite.McpArgs.TryGuid(__a, \"sprintId\"", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a REQUIRED Guid keeps the collapsing reader, because absence is already refused there")]
    public void A_required_guid_keeps_its_existing_reader()
    {
        var body = Wrapper(Emit(), "ThingUpdateTool");

        Assert.Contains("global::Neemle.Api.Lite.McpArgs.GidN(__a, \"id\")", body, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Neemle.Api.Lite.McpArgs.TryGuid(__a, \"id\"", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional Guid stays published OPTIONAL, so the advertised argument list does not move")]
    public void An_optional_guid_is_still_published_optional()
    {
        var entry = Catalogue(Emit());

        Assert.Contains("new(\"sprintId\", \"string\", false, ", entry, StringComparison.Ordinal);
        Assert.Contains("new(\"id\", \"string\", true, ", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an ABSENT optional id reaches the action as null, and is never confused with a bad one")]
    public void An_absent_optional_id_binds_to_null()
    {
        Assert.Equal("(none)", Sprint_(Ok($$"""{"id":"{{Item}}"}""")));
    }

    [Fact(DisplayName = "an explicit JSON null on an optional id means the same as omitting it")]
    public void An_explicit_null_optional_id_binds_to_null()
    {
        Assert.Equal("(none)", Sprint_(Ok($$"""{"id":"{{Item}}","sprintId":null}""")));
    }

    [Fact(DisplayName = "an EMPTY string on an optional id binds to null, the reading task.create has always had")]
    public void An_empty_string_optional_id_binds_to_null()
    {
        Assert.Equal("(none)", Sprint_(Ok($$"""{"id":"{{Item}}","sprintId":""}""")));
    }

    [Fact(DisplayName = "a well-formed optional id reaches the action as the value the caller sent")]
    public void A_well_formed_optional_id_reaches_the_action()
    {
        Assert.Equal(Sprint.ToString(), Sprint_(Ok($$"""{"id":"{{Item}}","sprintId":"{{Sprint}}"}""")));
    }

    [Fact(DisplayName = "a MALFORMED optional id is REFUSED in the tool's own words — not dropped, not masked")]
    public void A_malformed_optional_id_is_refused_in_the_tools_own_words()
    {
        var refusal = Error($$"""{"id":"{{Item}}","sprintId":"not-a-uuid"}""");

        Assert.Equal(Own, refusal);
        Assert.DoesNotContain("Thing not found or access denied", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the runtime reader carries its own wording for a caller no tool has worded a refusal for")]
    public void The_runtime_reader_words_its_own_refusal()
    {
        using var doc = JsonDocument.Parse("""{"sprintId":"not-a-uuid"}""");

        Assert.False(McpArgs.TryGuid(doc.RootElement, "sprintId", out var value, out var error));
        Assert.Null(value);
        Assert.Contains("sprintId must be a UUID", error, StringComparison.Ordinal);
        Assert.Contains("not-a-uuid", error, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the runtime reader refuses a value of the wrong JSON shape as well as an unparseable string")]
    public void The_runtime_reader_refuses_a_wrong_shape()
    {
        using var doc = JsonDocument.Parse("""{"sprintId":42}""");

        Assert.False(McpArgs.TryGuid(doc.RootElement, "sprintId", out var value, out var error));
        Assert.Null(value);
        Assert.Contains("sprintId must be a UUID", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal stops the call: a malformed optional id never reaches the action at all")]
    public void A_refused_optional_id_never_reaches_the_action()
    {
        var before = Calls();
        Error($$"""{"id":"{{Item}}","sprintId":"not-a-uuid"}""");

        Assert.Equal(before, Calls());
    }

    [Fact(DisplayName = "an optional Guid read strictly and given two alias spellings fails the build, naming the reader")]
    public void A_strict_optional_guid_cannot_be_aliased_two_ways()
    {
        var reported = Diagnostics(FixtureSource(""", "sprintId = sprintId | sprint" """, Declared))
            .Where(d => d.Id == "APILITE007").ToList();

        Assert.True(reported.Count == 1, "expected exactly one APILITE007, got " + reported.Count);
        Assert.Contains("sprintId", reported[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("TryGuid", reported[0].GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declared refusal on an optional slot with NO strict reading is still a named compile-time refusal")]
    public void A_declared_refusal_on_a_slot_with_no_strict_reading_is_refused()
    {
        var reported = Diagnostics(FixtureSource("", """, Malformed = ["note = note was unreadable"]"""))
            .Where(d => d.Id == "APILITE007").ToList();

        Assert.True(reported.Count == 1, "expected exactly one APILITE007, got " + reported.Count);
        Assert.Contains("note", reported[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("optional Guid", reported[0].GetMessage(), StringComparison.Ordinal);
    }

    private static string Sprint_(string seen)
    {
        const string marker = "sprint=";
        var start = seen.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the action did not report the sprint at all: {seen}");
        start += marker.Length;
        var end = seen.IndexOf('|', start);
        return end < 0 ? seen[start..] : seen[start..end];
    }

    private static string Catalogue(string generated)
    {
        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated catalogue was emitted at all:\n{generated}");
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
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

    private static string Emit() => EmitOf(FixtureSource("", Declared));

    private static string EmitOf(string source)
    {
        var (diagnostics, generated) = Run(source);
        Assert.True(
            diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the fixture must emit cleanly before its emitted text means anything: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return generated;
    }

    private static Diagnostic[] Diagnostics(string source) => Run(source).Diagnostics;

    private static (Diagnostic[] Diagnostics, string Generated) Run(string source) =>
        GeneratorCompileHarness.Generate(Compile(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("FxExec", source, GeneratorCompileHarness.ShippedReferences(), uniqueName: false);

    private static (Type Host, Type Controller) Build()
    {
        var (withWrappers, produced, _) = GeneratorCompileHarness.Run(Compile(FixtureSource("", Declared)), new McpToolGenerator());

        Assert.True(produced.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generator refused this fixture, so nothing below could execute: "
            + string.Join(" | ", produced.Select(d => d.Id + ":" + d.GetMessage())));

        using var image = new MemoryStream();
        var emitted = withWrappers.Emit(image);
        Assert.True(emitted.Success,
            "the fixture and its GENERATED wrapper did not compile together: "
            + string.Join(" | ", emitted.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));

        var assembly = Assembly.Load(image.ToArray());
        return (assembly.GetType("FxExec.FixtureHost")!, assembly.GetType("FxExec.ThingController")!);
    }

    private static readonly string Declared = $""", Malformed = ["sprintId = {Own}"]""";

    private static string FixtureSource(string aliases, string malformed) =>
        FixtureTemplate
            .Replace("{ALIASES}", aliases, StringComparison.Ordinal)
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal);

    private const string FixtureTemplate = """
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
                    Serialized = typeof(ThingJson),
                    Arguments = ["id = id"{ALIASES}]{MALFORMED})]
                public Task<Outcome<Thing>> Update(
                    [CurrentUser] Guid userId,
                    [CurrentPat] Pat pat,
                    Guid id,
                    Guid? sprintId,
                    string? note)
                {
                    Calls++;
                    var seen = "user=" + userId + "|sprint=" + (sprintId is { } s ? s.ToString() : "(none)")
                        + "|note=" + (note ?? "");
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
