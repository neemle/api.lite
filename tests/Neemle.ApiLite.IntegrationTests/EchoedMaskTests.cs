using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class EchoedMaskTests
{
    private const string Wire = "global::Neemle.ApiLite.McpWire";
    private const string Echo = "global::Neemle.ApiLite.McpArgs.Echo";

    private const string Mask = "Node not found or access denied: {nodeId|id}";
    private const string Rendered = "\"Node not found or access denied: \" + " + Echo + "(__k0 ?? __k1)";

    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");


    [Fact(DisplayName = "the echo is emitted through McpArgs.Echo and concatenated, never interpolated or spliced raw")]
    public void The_echo_reaches_the_message_through_the_runtime_helper_alone()
    {
        var body = Wrapper(Emit(Fixture()), "NodeReadTool");

        Assert.Contains(
            Compact($"? {Wire}.ToolError(__id, __e.Message is \"no such entry here\" ? __e.Message : {Rendered})"),
            Compact(body), StringComparison.Ordinal);
        Assert.Contains(
            Compact($"if (__outcome.Value is not {{ }} __v) {{ return {Wire}.ToolError(__id, {Rendered}); }}"),
            Compact(body), StringComparison.Ordinal);

        Assert.DoesNotContain("$\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("WriteRawValue", body, StringComparison.Ordinal);
        Assert.DoesNotContain("{nodeId", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ONE rendered expression answers both masked kinds, so a NotFound and a Forbidden cannot be worded apart")]
    public void The_two_masked_kinds_share_one_expression()
    {
        var body = Wrapper(Emit(Fixture()), "NodeReadTool");

        var collapse = body[body.IndexOf("if (__outcome.Error is { } __e)", StringComparison.Ordinal)..];
        var arm = collapse[..collapse.IndexOf("if (__outcome.Value is not", StringComparison.Ordinal)];

        Assert.Contains("OutcomeErrorKind.NotFound or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden", arm, StringComparison.Ordinal);
        Assert.Equal(1, Occurrences(arm, Echo + "("));
        Assert.Equal(1, Occurrences(arm, "Node not found or access denied"));
    }

    [Fact(DisplayName = "[SEC][UC-009] running BOTH masked arms with the same argument produces byte-identical output")]
    public void An_absent_row_and_a_denied_caller_echo_the_same_bytes()
    {
        var absent = Answer("""{"nodeId":"the-very-same-argument","mode":"absent"}""");
        var denied = Answer("""{"nodeId":"the-very-same-argument","mode":"denied"}""");

        Assert.Equal(absent, denied, StringComparer.Ordinal);
        Assert.Contains(
            "Node not found or access denied: the-very-same-argument", absent, StringComparison.Ordinal);
        Assert.DoesNotContain("structuredContent", absent, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] neither action message survives the collapse — only the caller's own argument does")]
    public void Neither_arms_own_wording_reaches_the_caller()
    {
        var absent = Answer("""{"nodeId":"the-very-same-argument","mode":"absent"}""");
        var denied = Answer("""{"nodeId":"the-very-same-argument","mode":"denied"}""");

        Assert.DoesNotContain("no node with that id", absent, StringComparison.Ordinal);
        Assert.DoesNotContain("caller may not read", denied, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the alias spelling is echoed when it is the one the caller used")]
    public void The_fallback_chain_echoes_whichever_spelling_arrived()
    {
        Assert.Contains(
            "access denied: only-through-the-alias",
            Answer("""{"id":"only-through-the-alias","mode":"absent"}"""), StringComparison.Ordinal);
        Assert.Contains(
            "access denied: (null)", Answer("""{"mode":"absent"}"""), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refusal that is neither absence nor denial keeps its own wording and never picks up the echo")]
    public void A_validation_refusal_is_not_masked_and_not_echoed()
    {
        var answered = Answer("""{"nodeId":"whatever","mode":"unreadable"}""");

        Assert.Contains("that is not a node reference", answered, StringComparison.Ordinal);
        Assert.Contains("structuredContent", answered, StringComparison.Ordinal);
        Assert.DoesNotContain("Node not found or access denied", answered, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a second mask still survives the collapse, and the echoing Mask answers everything else")]
    public void The_entry_mask_and_an_echoing_mask_coexist()
    {
        Assert.Contains(
            "no such entry here", Answer("""{"nodeId":"whatever","mode":"entry"}"""), StringComparison.Ordinal);
        Assert.Contains(
            "access denied: whatever", Answer("""{"nodeId":"whatever","mode":"absent"}"""), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Mask that names nothing emits exactly the bare literal it emitted before echoes existed")]
    public void A_mask_without_a_placeholder_is_untouched()
    {
        var body = Wrapper(Emit(Fixture(mask: "Node not found or access denied")), "NodeReadTool");

        Assert.Contains(
            Compact($"? {Wire}.ToolError(__id, __e.Message is \"no such entry here\" ? __e.Message : "
            + "\"Node not found or access denied\")"),
            Compact(body), StringComparison.Ordinal);
        Assert.DoesNotContain(Echo, body, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a placeholder naming nothing the wrapper binds fails the build, naming the tool and the placeholder")]
    public void An_unbound_placeholder_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(mask: "Node not found: {parcelId}")));

        Assert.Contains("node.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("parcelId", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a placeholder misspelling a real argument is refused, and the refusal lists what IS bound")]
    public void A_misspelled_placeholder_is_refused_and_the_bound_set_is_listed()
    {
        var reported = Only(Diagnostics(Fixture(mask: "Node not found: {nodeID}")));

        Assert.Contains("nodeID", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("id, mode, nodeId, scopeId", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] a placeholder naming a PARSED argument is refused — an echo hands back the caller's own text")]
    public void A_placeholder_over_a_non_text_binding_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(mask: "Node not found: {scopeId}")));

        Assert.Contains("scopeId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("GidN", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a Mask this generator cannot read is refused rather than emitted as its own braces")]
    [InlineData("Node not found: {nodeId", "never closed")]
    [InlineData("Node not found: {}", "names no argument")]
    [InlineData("Node not found: { | }", "names no argument")]
    [InlineData("Node not found: {nodeId|nodeId}", "twice")]
    public void An_unreadable_mask_is_refused(string mask, string because)
    {
        var reported = Only(Diagnostics(Fixture(mask: mask)));

        Assert.Contains(because, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a REQUIRED argument whose bind failure would print the Mask is refused rather than shown the braces")]
    public void A_required_binding_under_an_echoing_mask_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(tenant: "Guid scopeId")));

        Assert.Contains("scopeId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Malformed", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "only the Mask renders a placeholder — every literal matched byte for byte refuses one")]
    [InlineData("""            EntryMask = "no entry: {nodeId}",""", "EntryMask")]
    [InlineData("""            PublishedRefusals = new[] { "read-only: {nodeId}" },""", "PublishedRefusals")]
    [InlineData("""            Malformed = new[] { "nodeId = unreadable: {nodeId}" },""", "Malformed")]
    public void A_placeholder_outside_the_Mask_is_refused(string declaration, string named)
    {
        var reported = Only(Diagnostics(Fixture(entryMask: declaration)));

        Assert.Contains(named, reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Only the Mask renders one", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the echo has ONE implementation, in the runtime library — a host cannot grow a second")]
    public void The_runtime_library_must_declare_the_echo()
    {
        var reported = Only(Diagnostics(Fixture().Replace(
            "public static string Echo(", "public static string NotTheEchoTheWrapperCalls(",
            StringComparison.Ordinal)));

        Assert.Contains("Echo", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Neemle.ApiLite.McpArgs", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the echoed value is bounded by McpArgs.Echo before it reaches the message")]
    public void The_echoed_value_is_bounded_where_the_runtime_bounds_it()
    {
        var sent = new string('x', 500);
        var answered = Answer(
            """{"mode":"absent","nodeId":""" + JsonSerializer.Serialize(sent) + "}");

        Assert.Contains("access denied: " + new string('x', 80) + "…", answered, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 81), answered, StringComparison.Ordinal);
    }


    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var at = haystack.IndexOf(needle, StringComparison.Ordinal);
             at >= 0;
             at = haystack.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string Answer(string argumentsJson)
    {
        var assembly = Executable.Value;
        var host = assembly.GetType("FxEchoed.FixtureHost", throwOnError: true)!;

        var pat = Activator.CreateInstance(assembly.GetType("FxEchoed.Pat", throwOnError: true)!)!;

        using var document = JsonDocument.Parse(argumentsJson);

        var dispatch = host.GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("the generated dispatcher was not emitted");

        var answered = dispatch.Invoke(
            Activator.CreateInstance(host)!,
            ["node.read", new Provider(assembly), pat, "1", Caller, document.RootElement.Clone()]);

        Assert.True(answered is not null, "the generated dispatcher did not route 'node.read'");
        return ((Task<string>)answered!).GetAwaiter().GetResult();
    }

    private sealed class Provider(Assembly assembly) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            assembly.GetType(serviceType.FullName ?? "") is { } local ? Activator.CreateInstance(local) : null;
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
        return GeneratorCompileHarness.Flat(end < 0 ? generated[start..] : generated[start..end]);
    }

    private static Diagnostic Only(Diagnostic[] diagnostics)
    {
        var reported = diagnostics.Where(d => d.Id == "APILITE007").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE007, got {reported.Count}: "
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
        GeneratorCompileHarness.Compile("FxEchoed", source, Framework);

    private static readonly MetadataReference[] Framework =
    [
        .. GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true),
        TestMetadataCache.FromFile(typeof(SampleOrm.DbActor).Assembly.Location),
    ];

    private static string Fixture(
        string mask = Mask,
        string entryMask = """            EntryMask = "no such entry here",""",
        string tenant = "Guid? scopeId") =>
        FixtureTemplate
            .Replace("{MASK}", mask, StringComparison.Ordinal)
            .Replace("{ENTRYMASK}", entryMask, StringComparison.Ordinal)
            .Replace("{TENANT}", tenant, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Linq;
        using System.Text.Json;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            public enum McpTenancyClass { Bound, Resolved, TenantFree }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpTenancyAttribute(McpTenancyClass scope) : Attribute
            {
                public McpTenancyClass Scope { get; } = scope;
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
                public string[] PublishedRefusals { get; set; } = new string[0];
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
                public string[] Malformed { get; set; } = new string[0];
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

                public static string Echo(string? value) =>
                    value is null ? "(null)" : value.Length <= 80 ? value : value.Substring(0, 80) + "…";

                private static string? Text(JsonElement a, string name) =>
                    a.ValueKind == JsonValueKind.Object
                    && a.TryGetProperty(name, out var v)
                    && v.ValueKind == JsonValueKind.String
                        ? v.GetString()
                        : null;
            }
        }

        namespace FxEchoed
        {
            public sealed class Pat
            {
                public Guid Id { get; set; }
                public Guid UserId { get; set; }
            }

            public sealed class Node
            {
                public Guid Id { get; set; }
                public Guid TenantId { get; set; }
                public Guid ScopeId { get; set; }
                public string Reference { get; set; } = "";
            }

            public static class NodeView
            {
                public static string Render(Node node) => "node " + node.Reference;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Node))]
            public sealed class NodeJson { }

            public sealed class NodeStore { }

            public sealed class NodeController
            {
                public NodeController(NodeStore store) { Store = store; }

                public NodeStore Store { get; }

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("node.read",
                    Mask = "{MASK}",
        {ENTRYMASK}
                    View = typeof(NodeView),
                    Serialized = typeof(NodeJson),
                    StampFrom = ".")]
                public Task<Neemle.ApiLite.Outcome<Node>> Read(
                    [CurrentUser] Guid userId, string? nodeId, string? id, string? mode, {TENANT})
                {
                    var reference = nodeId ?? id ?? "";
                    return Task.FromResult(mode switch
                    {
                        "absent" => Neemle.ApiLite.Outcome<Node>.NotFound("no node with that id"),
                        "denied" => Neemle.ApiLite.Outcome<Node>.Forbidden("caller may not read that node's scope"),
                        "entry" => Neemle.ApiLite.Outcome<Node>.NotFound("no such entry here"),
                        "unreadable" => Neemle.ApiLite.Outcome<Node>.Invalid("that is not a node reference"),
                        _ => Neemle.ApiLite.Outcome<Node>.Ok(new Node { Reference = reference }),
                    });
                }
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("node.read", "read one node",
                        [Opt("nodeId", "node UUID"), Opt("id", "alias for nodeId"), Opt("mode", "which arm to take"),
                         Opt("scopeId", "scope UUID")]),
                };
            }
        }
        """;
}
