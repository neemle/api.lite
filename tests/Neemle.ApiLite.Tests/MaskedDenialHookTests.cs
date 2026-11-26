using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class MaskedDenialHookTests
{
    private const string Wire = "global::Neemle.ApiLite.McpWire";

    private const string ProjectMask = "Project not found or access denied";
    private const string EntryMask = "no active memory entry for this key";

    private const string WrapperAbsent = "wrapper-absent";
    private const string WrapperDenied = "wrapper-denied";
    private const string EntryAbsent = "entry-absent";
    private const string EntryDenied = "entry-denied";
    private const string Unreadable = "unreadable";

    private const string NoRowShape = "APILITE015";

    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Project = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid PatId = Guid.Parse("66666666-6666-6666-6666-666666666666");


    [Fact(DisplayName = "[SEC][SI-8] at the ENTRY depth an absent row and a denied caller answer with identical bytes and no structuredContent")]
    public void The_entry_depth_absence_and_denial_are_one_answer()
    {
        var absent = Answer(EntryAbsent).Wire;
        var denied = Answer(EntryDenied).Wire;

        AssertMasked(absent, EntryMask);
        AssertMasked(denied, EntryMask);
        Assert.Equal(absent, denied);
    }

    [Fact(DisplayName = "[SEC][SI-8] at the WRAPPER depth an absent row and a denied caller answer with identical bytes and no structuredContent")]
    public void The_wrapper_depth_absence_and_denial_are_one_answer()
    {
        var absent = Answer(WrapperAbsent).Wire;
        var denied = Answer(WrapperDenied).Wire;

        AssertMasked(absent, ProjectMask);
        AssertMasked(denied, ProjectMask);
        Assert.Equal(absent, denied);
    }

    [Fact(DisplayName = "[SEC][SI-8] two masks are TWO identity relations — the depths answer differently, and the wrapper depth never carries the entry literal")]
    public void The_two_depths_are_told_apart_from_each_other_and_never_leak_across()
    {
        var wrapper = Answer(WrapperDenied).Wire;
        var entry = Answer(EntryDenied).Wire;

        Assert.NotEqual(wrapper, entry);
        Assert.DoesNotContain(EntryMask, wrapper, StringComparison.Ordinal);
        Assert.DoesNotContain(ProjectMask, entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refusal that is neither absence nor denial keeps its own wording AND its machine-readable kind")]
    public void A_validation_refusal_is_not_swallowed_by_either_mask()
    {
        var answered = Answer(Unreadable).Wire;

        Assert.Contains("structuredContent", answered, StringComparison.Ordinal);
        Assert.Contains("validation", answered, StringComparison.Ordinal);
        Assert.DoesNotContain(ProjectMask, answered, StringComparison.Ordinal);
        Assert.DoesNotContain(EntryMask, answered, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a DENIED caller writes exactly one denial row, carrying the MCP token, the operation and the argument the caller sent")]
    public void A_denied_caller_is_recorded_once_with_its_operation_and_metadata()
    {
        var answered = Answer(EntryDenied);

        var row = Assert.Single(answered.Denials);
        Assert.Equal(
            $"denied|memory_entry|get|{Project}|{Caller}|{PatId}|key={EntryDenied}",
            row,
            StringComparer.Ordinal);
    }

    [Theory(DisplayName = "nothing but a denial writes a denial row")]
    [InlineData(WrapperAbsent)]
    [InlineData(WrapperDenied)]
    [InlineData(EntryAbsent)]
    [InlineData(Unreadable)]
    [InlineData("a key that is there")]
    public void An_answer_that_is_not_a_denial_records_nothing(string key)
    {
        Assert.Empty(Answer(key).Denials);
    }

    [Fact(DisplayName = "an argument that could not be bound is refused BEFORE the action runs, so it is never recorded as a denial")]
    public void An_unbindable_argument_is_not_a_denial()
    {
        var answered = Invoke($$"""{"projectId":"{{Project}}"}""");

        AssertMasked(answered.Wire, ProjectMask);
        Assert.Empty(answered.Denials);
    }


    [Fact(DisplayName = "the denial hook is reached on the Forbidden arm only, before the answer is rendered")]
    public void The_denial_hook_sits_on_the_forbidden_arm_ahead_of_the_render()
    {
        var body = Wrapper(Emit(Fixture()), "EntryReadTool");

        var call = body.IndexOf(".Read(", StringComparison.Ordinal);
        var hook = body.IndexOf(
            "if (__outcome.Error is { Kind: global::Neemle.ApiLite.OutcomeErrorKind.Forbidden }) "
            + "{ await AuditDenial(__pat, __uid, __b0, \"memory_entry\", \"get\", [(\"key\", __b1)]); }",
            StringComparison.Ordinal);
        var collapse = body.IndexOf("global::Neemle.ApiLite.OutcomeErrorKind.NotFound", StringComparison.Ordinal);
        var render = body.IndexOf($"return {Wire}.ToolText(", StringComparison.Ordinal);

        Assert.True(hook >= 0, $"no denial hook was emitted at all:\n{body}");
        Assert.True(call < hook, "a caller can only be refused by an action that ran");
        Assert.True(hook < collapse, "the denial row must be written before the masked answer is chosen");
        Assert.True(collapse < render, "a denial is answered before the OK value is rendered");
    }

    [Fact(DisplayName = "the second mask lets ONE declared literal survive the collapse and sends every other denial to the Mask")]
    public void The_entry_literal_is_the_only_one_that_survives_the_collapse()
    {
        var body = Wrapper(Emit(Fixture()), "EntryReadTool");

        Assert.Contains(
            $"? {Wire}.ToolError(__id, __e.Message is \"{EntryMask}\" ? __e.Message : \"{ProjectMask}\")",
            body,
            StringComparison.Ordinal);
        Assert.Contains(
            $"if (!(__outcome.Value is {{ }} __v)) {{ return {Wire}.ToolError(__id, \"{ProjectMask}\"); }}",
            body,
            StringComparison.Ordinal);

        var survivor = body[body.IndexOf("__e.Message is", StringComparison.Ordinal)..];
        var masked = $"\"{ProjectMask}\")";
        Assert.DoesNotContain(
            "BuildToolErrorEnvelope", survivor[..(survivor.IndexOf(masked, StringComparison.Ordinal) + masked.Length)],
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a tool declaring neither capability emits exactly what it emitted before either existed")]
    public void An_undeclaring_tool_is_untouched()
    {
        var body = Wrapper(Emit(Fixture(entryMask: "", denial: "", tenant: "", facts: "")), "EntryReadTool");

        Assert.Contains(
            "if (__outcome.Error is { } __e) { "
            + "return __e.Kind is global::Neemle.ApiLite.OutcomeErrorKind.NotFound or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden "
            + $"? {Wire}.ToolError(__id, \"{ProjectMask}\") "
            + $": {Wire}.ToolError(__id, __e.Message, {Wire}.BuildToolErrorEnvelope(__e.Kind, __e.Message)); }}",
            body,
            StringComparison.Ordinal);
        Assert.DoesNotContain("AuditDenial", body, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a second mask spelled exactly like the first is refused — it claims two identity relations and delivers one")]
    public void An_entry_mask_that_repeats_the_mask_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(entryMask: ProjectMask)));

        Assert.Contains("EntryMask", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an argument literal spelled like the ENTRY mask is refused for the reason it is refused for the Mask")]
    public void A_malformed_literal_that_repeats_the_entry_mask_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(malformed: $""", Malformed = ["key = {EntryMask}"]""")));

        Assert.Contains("EntryMask", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a denial hook with no tenant is refused — a row filed against nothing is filed against everything")]
    public void A_denial_hook_without_a_tenant_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(tenant: "")));

        Assert.Contains("DenialTenant", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a denial hook naming a tenant the wrapper binds nothing from is refused BY NAME")]
    public void A_denial_tenant_that_is_not_an_argument_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(tenant: "workspaceId")));

        Assert.Contains("workspaceId", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a denial fact taken from something other than a text argument is refused rather than rendered")]
    public void A_denial_fact_from_a_non_text_argument_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(facts: """, DenialFacts = ["key = projectId"]""")));

        Assert.Contains("GidN", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host with no AuditDenial member is refused BY NAME rather than emitting a wrapper that records nothing")]
    public void A_host_without_the_denial_hook_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture().Replace(
            "public Task AuditDenial(", "public Task NotTheHookTheWrapperCalls(", StringComparison.Ordinal)));

        Assert.Contains("AuditDenial", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the shape of a denial row without the hook that writes it is refused — it reads as though refusals were recorded")]
    public void Denial_metadata_without_a_denial_hook_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(denial: "")));

        Assert.Contains("AuditDenial", reported.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "[SEC][SI-8] AuditDenial for an entity type the host declares no row shape for is refused AT COMPILE TIME, naming the tool")]
    public void A_denial_for_an_entity_type_the_host_cannot_record_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(denial: """
                AuditDenial = "work_item get",
        """)), NoRowShape);

        var message = reported.GetMessage();
        Assert.Contains("entry.read", message, StringComparison.Ordinal);
        Assert.Contains("work_item", message, StringComparison.Ordinal);
        Assert.Contains("memory_entry", message, StringComparison.Ordinal);
        Assert.Contains("FxMasked.FixtureHost", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host whose denial hook declares NO row shapes is refused, so the declaration cannot be silently absent")]
    public void A_host_that_declares_no_denial_row_shape_at_all_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(denialRows: "")), NoRowShape);

        Assert.Contains("carries no [McpDenialRows]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("entry.read", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a SECOND declared entity type is emitted — the refusal reads the host's declaration, not a name the generator knows")]
    public void An_entity_type_the_host_declares_is_emitted_whatever_it_is_called()
    {
        var body = Wrapper(Emit(Fixture(
            denial: """
                    AuditDenial = "work_item get",
            """,
            denialRows: """[McpDenialRows("memory_entry", "work_item")]""")), "EntryReadTool");

        Assert.Contains(
            "await AuditDenial(__pat, __uid, __b0, \"work_item\", \"get\", [(\"key\", __b1)]);",
            body,
            StringComparison.Ordinal);
    }


    private readonly record struct Answered(string Wire, IReadOnlyList<string> Denials);

    private static Answered Answer(string key) =>
        Invoke($$"""{"projectId":"{{Project}}","key":"{{key}}"}""");

    private static Answered Invoke(string argumentsJson)
    {
        var assembly = Executable.Value;
        var host = assembly.GetType("FxMasked.FixtureHost", throwOnError: true)!;

        var recorded = (IList<string>)host
            .GetField("DenialRows", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;
        recorded.Clear();

        var pat = Activator.CreateInstance(assembly.GetType("FxMasked.Pat", throwOnError: true)!)!;
        pat.GetType().GetProperty("Id")!.SetValue(pat, PatId);
        pat.GetType().GetProperty("UserId")!.SetValue(pat, Caller);

        using var document = JsonDocument.Parse(argumentsJson);

        var dispatch = host.GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("the generated dispatcher was not emitted");

        var answered = dispatch.Invoke(
            Activator.CreateInstance(host)!,
            ["entry.read", new Provider(assembly), pat, "1", Caller, document.RootElement.Clone()]);

        Assert.True(answered is not null, "the generated dispatcher did not route 'entry.read'");

        return new Answered(((Task<string>)answered!).GetAwaiter().GetResult(), recorded.ToList());
    }

    private sealed class Provider(Assembly assembly) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            assembly.GetType(serviceType.FullName ?? "") is { } local ? Activator.CreateInstance(local) : null;
    }

    private static void AssertMasked(string wire, string expected)
    {
        using var document = JsonDocument.Parse(wire);
        var result = document.RootElement.GetProperty("result");

        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal(expected, result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparer.Ordinal);
        Assert.False(result.TryGetProperty("structuredContent", out _));
        Assert.Equal(["isError", "content"], result.EnumerateObject().Select(p => p.Name).ToList());
        Assert.DoesNotContain("structuredContent", wire, StringComparison.Ordinal);
    }


    private static readonly Lazy<Assembly> Executable = new(Build, isThreadSafe: true);

    private static Assembly Build()
    {
        CSharpGeneratorDriver.Create(new McpToolGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(Fixture()), out var output, out var diagnostics);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success,
            "the fixture and its generated wrapper must COMPILE before anything they do can be measured: "
            + string.Join(" | ", emitted.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));

        return Assembly.Load(image.ToArray());
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return GeneratorCompileHarness.Flat(end < 0 ? generated.Substring(start) : generated[start..end]);
    }

    private static Diagnostic Only(Diagnostic[] diagnostics, string id = "APILITE007")
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static string Emit(string source)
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
        GeneratorCompileHarness.Compile("FxMasked", source, Framework);

    private static readonly MetadataReference[] Framework =
    [
        .. GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true),
        TestMetadataCache.FromFile(typeof(MicroOrm.DbActor).Assembly.Location),
    ];

    private static string Fixture(
        string entryMask = EntryMask,
        string denial = """
                AuditDenial = "memory_entry get",
        """,
        string tenant = "projectId",
        string facts = """, DenialFacts = ["key = key"]""",
        string malformed = "",
        string denialRows = """[McpDenialRows("memory_entry")]""") =>
        FixtureTemplate
            .Replace("{DENIALROWS}",
                denialRows.Length == 0 ? "" : "        " + denialRows,
                StringComparison.Ordinal)
            .Replace("{ENTRYMASK}",
                entryMask.Length == 0 ? "" : $"""
                        EntryMask = "{entryMask}",
                """.TrimEnd(),
                StringComparison.Ordinal)
            .Replace("{DENIAL}", denial.TrimEnd(), StringComparison.Ordinal)
            .Replace("{TENANT}",
                tenant.Length == 0 ? "" : $"""
                        DenialTenant = "{tenant}",
                """.TrimEnd(),
                StringComparison.Ordinal)
            .Replace("{FACTS}", facts, StringComparison.Ordinal)
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Linq;
        using System.Text.Json;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            public enum McpAccountScopeClass { Bound, Resolved, AccountFree }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpAccountScopeAttribute(McpAccountScopeClass scope) : Attribute
            {
                public McpAccountScopeClass Scope { get; } = scope;
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpToolAttribute : Attribute
            {
                public McpToolAttribute(string tool) { Tool = tool; }
                public string Tool { get; }
                public string Mask { get; set; } = "";
                public string EntryMask { get; set; } = "";
                public string AuditDenial { get; set; } = "";
                public string DenialTenant { get; set; } = "";
                public string[] DenialFacts { get; set; } = new string[0];
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
                public string[] Malformed { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpDenialRowsAttribute : Attribute
            {
                public McpDenialRowsAttribute(params string[] entityTypes) { EntityTypes = entityTypes; }
                public string[] EntityTypes { get; }
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }
        }

        namespace Neemle.ApiLite
        {
            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            public readonly struct OutcomeError
            {
                public OutcomeError(OutcomeErrorKind kind, string message) { Kind = kind; Message = message; }
                public OutcomeErrorKind Kind { get; }
                public string Message { get; }
            }

            public readonly struct Outcome<T>
            {
                private Outcome(T? value, OutcomeError? error) { Value = value; Error = error; }
                public T? Value { get; }
                public OutcomeError? Error { get; }
                public static Outcome<T> Ok(T value) => new Outcome<T>(value, null);
                public static Outcome<T> Forbidden(string m) => new Outcome<T>(default, new OutcomeError(OutcomeErrorKind.Forbidden, m));
                public static Outcome<T> NotFound(string m) => new Outcome<T>(default, new OutcomeError(OutcomeErrorKind.NotFound, m));
                public static Outcome<T> Invalid(string m) => new Outcome<T>(default, new OutcomeError(OutcomeErrorKind.Validation, m));
            }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) =>
                    "{\"id\":\"" + id + "\",\"result\":{\"isError\":true,\"content\":[{\"type\":\"text\",\"text\":"
                    + Quote(message) + "}]"
                    + (structured is null ? "" : ",\"structuredContent\":" + structured) + "}}";

                public static string ToolText(string id, string message, string? structured = null) =>
                    "{\"id\":\"" + id + "\",\"result\":{\"content\":[{\"type\":\"text\",\"text\":"
                    + Quote(message) + "}]"
                    + (structured is null ? "" : ",\"structuredContent\":" + structured) + "}}";

                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) =>
                    "{\"schemaVersion\":1,\"type\":\"tool_error\",\"kind\":"
                    + Quote(kind.ToString().ToLowerInvariant()) + "}";

                private static string Quote(string value) =>
                    "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            }


            // The two records the generated catalogue entry is built from. Declared here, in the fixture,
            // for the same reason McpWire and McpArgs are: what the wrapper compiles against has to be
            // visible in the file that asserts on it, not inherited from whatever the test assembly
            // happens to reference.
            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);
            public static class McpArgs
            {
                public static Guid? GidN(JsonElement a, string name) =>
                    Text(a, name) is { } s && Guid.TryParse(s, out var g) ? g : (Guid?)null;

                public static string? Str(JsonElement a, string name) => Text(a, name);

                private static string? Text(JsonElement a, string name) =>
                    a.ValueKind == JsonValueKind.Object
                    && a.TryGetProperty(name, out var v)
                    && v.ValueKind == JsonValueKind.String
                        ? v.GetString()
                        : null;
            }
        }

        namespace FxMasked
        {
            public sealed class Pat
            {
                public Guid Id { get; set; }
                public Guid UserId { get; set; }
            }

            public sealed class Entry
            {
                public Guid Id { get; set; }
                public Guid WorkspaceId { get; set; }
                public Guid ProjectId { get; set; }
                public string Key { get; set; } = "";
            }

            public static class EntryView
            {
                public static string Render(Entry entry) => "entry " + entry.Key;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Entry))]
            public sealed class EntryJson { }

            public sealed class EntryStore { }

            public sealed class EntryController
            {
                public EntryController(EntryStore store) { Store = store; }

                public EntryStore Store { get; }

                public const string ProjectMask = "Project not found or access denied";
                public const string EntryLiteral = "no active memory entry for this key";

                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("entry.read",
                    Mask = ProjectMask,
        {ENTRYMASK}
        {DENIAL}
        {TENANT}
                    View = typeof(EntryView),
                    Serialized = typeof(EntryJson),
                    StampFrom = "."{FACTS}{MALFORMED})]
                public Task<Neemle.ApiLite.Outcome<Entry>> Read([CurrentUser] Guid userId, Guid projectId, string key) =>
                    Task.FromResult(key switch
                    {
                        "wrapper-absent" => Neemle.ApiLite.Outcome<Entry>.NotFound("no project with that id"),
                        "wrapper-denied" => Neemle.ApiLite.Outcome<Entry>.NotFound(ProjectMask),
                        "entry-absent" => Neemle.ApiLite.Outcome<Entry>.NotFound(EntryLiteral),
                        "entry-denied" => Neemle.ApiLite.Outcome<Entry>.Forbidden(EntryLiteral),
                        "unreadable" => Neemle.ApiLite.Outcome<Entry>.Invalid("key is longer than a key may be"),
                        _ => Neemle.ApiLite.Outcome<Entry>.Ok(
                            new Entry { Id = projectId, WorkspaceId = projectId, ProjectId = projectId, Key = key }),
                    });
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public static readonly System.Collections.Generic.List<string> DenialRows = new();

                public Task Audit(
                    Pat pat, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

        {DENIALROWS}
                public Task AuditDenial(
                    Pat pat, Guid userId, Guid projectId, string entityType, string operation,
                    (string Key, string? Value)[] facts)
                {
                    DenialRows.Add(
                        "denied|" + entityType + "|" + operation + "|" + projectId + "|" + userId + "|" + pat.Id + "|"
                        + string.Join(",", facts.Select(f => f.Key + "=" + f.Value)));
                    return Task.CompletedTask;
                }

                public void Stamp(Guid workspaceId, Guid projectId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("entry.read", "read one remembered entry",
                        [Req("projectId", "project UUID"), Req("key", "entry key")]),
                };
            }
        }
        """;
}
