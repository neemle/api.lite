using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class VocabularyPlaceholderTests
{

    [Fact(DisplayName = "a description renders {values} as the ValuesFrom members, joined with a pipe")]
    public void The_placeholder_renders_the_enums_members()
    {
        var doc = OpenApi(
            """Read([ApiParam("one of {values}. Matched case-insensitively.", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed, archived }");

        Assert.Contains(
            Described("one of open|closed|archived. Matched case-insensitively."),
            doc, StringComparison.Ordinal);
    }

    private static string Described(string value) => "\\\"description\\\":\\\"" + value + "\\\"";

    [Fact(DisplayName = "the enum stays the only place the members are written — adding one rewrites the SENTENCE too")]
    public void Adding_a_member_rewrites_the_sentence()
    {
        const string declaration =
            """Read([ApiParam("one of {values}.", ValuesFrom = typeof(Phase))] string? phase)""";

        Assert.Contains(
            Described("one of open|closed."),
            OpenApi(declaration, "public enum Phase { open, closed }"), StringComparison.Ordinal);
        Assert.Contains(
            Described("one of open|closed|archived."),
            OpenApi(declaration, "public enum Phase { open, closed, archived }"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a description that opens no placeholder is published as its own bytes")]
    public void A_description_without_a_placeholder_is_untouched()
    {
        var doc = OpenApi("""Read([ApiParam("plain prose, no braces anywhere in it")] string? phase)""");

        Assert.Contains(
            Described("plain prose, no braces anywhere in it"), doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the rendered sentence is what the generated MCP catalogue entry publishes as the hint")]
    public void The_rendered_sentence_reaches_the_mcp_hint()
    {
        var generated = EmitMcp(McpFixture());

        Assert.Contains(
            "new(\"phase\", \"string\", false, \"one of open|closed|archived. Matched case-insensitively.\", false, null)",
            generated, StringComparison.Ordinal);
        Assert.DoesNotContain("{values}", generated, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "{values} on a parameter that declares no ValuesFrom is APILITE012, naming the placeholder")]
    public void A_placeholder_with_no_vocabulary_is_a_build_error()
    {
        var reported = Only(Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("one of {values}, and nothing else is accepted here")] string? phase)""")));

        Assert.Contains("{values}", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("ValuesFrom", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("its own braces", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a placeholder naming anything else is APILITE012, naming it and what IS rendered")]
    public void An_unknown_placeholder_is_a_build_error()
    {
        var reported = Only(Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("one of {members}, which is not the spelling", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }")));

        Assert.Contains("'{members}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("names no vocabulary", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("write '{values}'", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a '{' that is never closed is APILITE012 rather than braces handed to the caller")]
    public void An_unclosed_brace_is_a_build_error()
    {
        var reported = Only(Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("one of {values, and the brace never closes", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }")));

        Assert.Contains("is never closed", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a placeholder that names nothing is APILITE012")]
    public void An_empty_placeholder_is_a_build_error()
    {
        var reported = Only(Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("one of {  }, which names nothing at all", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }")));

        Assert.Contains("names nothing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an MCP-only action whose description does NOT render its ValuesFrom is APILITE012")]
    public void A_vocabulary_no_mcp_description_renders_is_a_build_error()
    {
        var reported = Only(Diagnose(Probe("""[McpTool("thing.read")]""",
            """Read([ApiParam("which phase to read, described but not rendering it", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }")));

        Assert.Contains("no enum keyword in the inputSchema", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("{values}", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an MCP-only action whose description DOES render it raises nothing — that is the whole narrowing")]
    public void A_rendered_vocabulary_on_an_mcp_only_action_is_accepted()
    {
        var diagnostics = Diagnose(Probe("""[McpTool("thing.read")]""",
            """Read([ApiParam("one of {values}, matched case-insensitively", ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }"));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory(DisplayName = "a CHECKED constraint on an MCP-only action is still APILITE012 — the narrowing is the vocabulary, not the checks")]
    [InlineData("""Read([ApiParam("which phase", Values = new[] { "open" })] string? phase)""")]
    [InlineData("""Read([ApiParam("which phase", MinLength = 2)] string? phase)""")]
    [InlineData("""Read([ApiParam("which phase", MaxLength = 9)] string? phase)""")]
    [InlineData("""Read([ApiParam("which phase", Format = "uuid")] string? phase)""")]
    public void A_checked_constraint_on_an_mcp_only_action_is_still_refused(string signature)
    {
        var reported = Only(Diagnose(Probe("""[McpTool("thing.read")]""", signature)));

        Assert.Contains("verified by nothing", reported.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the MCP wrapper refuses an unresolvable placeholder by TOOL name, before any hint is emitted")]
    public void The_wrapper_refuses_an_unresolvable_placeholder_naming_the_tool()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "one of {members}, which is not the spelling", vocabulary: "typeof(Phase)")));

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'{members}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("its own braces in tools/list", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the wrapper's refusal fires for a missing vocabulary too, naming the tool")]
    public void The_wrapper_refuses_a_placeholder_with_no_vocabulary()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(vocabulary: null)));

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("ValuesFrom", reported.GetMessage(), StringComparison.Ordinal);
    }


    private static Diagnostic Only(Diagnostic[] diagnostics)
    {
        var reported = diagnostics.Where(d => d.Id == "APILITE012").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE012, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static Diagnostic OnlyMcp(Diagnostic[] diagnostics)
    {
        var reported = diagnostics.Where(d => d.Id == "APILITE007").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE007, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static Diagnostic[] Diagnose(string source) =>
        [.. GeneratorCompileHarness.Run(Compile(source), new ApiGenerator()).Diagnostics];

    private static string OpenApi(string signature, string extra = "")
    {
        var run = GeneratorCompileHarness.Run(
            Compile(Probe("""[Get("things")]""", signature, extra)), new OpenApiGenerator());

        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var text = run.Text("ApiLite.OpenApi.g.cs");
        Assert.False(string.IsNullOrWhiteSpace(text), "the generator produced no OpenAPI document");
        return text;
    }

    private static string Probe(string actionAttributes, string signature, string extra = "") => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace VocabularyProbe;

        {{extra}}

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile(
            "VocabularyProbe", source, References, uniqueName: false, parseOptions: CSharpParseOptions.Default);

    private static readonly MetadataReference[] References = GeneratorCompileHarness.LoadedAssemblyReferences();


    private static Diagnostic[] DiagnoseMcp(string source) => RunMcp(source).Diagnostics;

    private static string EmitMcp(string source)
    {
        var (diagnostics, generated) = RunMcp(source);
        Assert.True(
            diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the fixture must emit cleanly before its emitted text means anything: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return generated;
    }

    private static (Diagnostic[] Diagnostics, string Generated) RunMcp(string source) =>
        GeneratorCompileHarness.Generate(CompileMcp(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation CompileMcp(string source) =>
        GeneratorCompileHarness.Compile("VocabularyMcp", source, Framework);

    private static readonly MetadataReference[] Framework = GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true);

    private static string McpFixture(
        string description = "one of {values}. Matched case-insensitively.",
        string? vocabulary = "typeof(Phase)") =>
        McpFixtureTemplate
            .Replace("{DESCRIPTION}", description, StringComparison.Ordinal)
            .Replace("{VOCABULARY}", vocabulary is null ? "" : ", ValuesFrom = " + vocabulary, StringComparison.Ordinal);

    private const string McpFixtureTemplate = """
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
                public string Description { get; set; } = "";
                public string Mask { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class ApiParamAttribute : Attribute
            {
                public ApiParamAttribute(string description) { Description = description; }
                public ApiParamAttribute() { Description = ""; }
                public string Description { get; }
                public Type? ValuesFrom { get; set; }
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
                public static Outcome<T> NotFound(string m) => new Outcome<T>(default, new OutcomeError(OutcomeErrorKind.NotFound, m));
            }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => message;
                public static string ToolText(string id, string message, string? structured = null) => message;
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => message;
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static string? Str(JsonElement a, string name) =>
                    a.ValueKind == JsonValueKind.Object
                    && a.TryGetProperty(name, out var v)
                    && v.ValueKind == JsonValueKind.String
                        ? v.GetString()
                        : null;
            }
        }

        namespace VocabularyMcp
        {
            public enum Phase { open, closed, archived }

            public sealed class Pat
            {
                public Guid Id { get; set; }
                public Guid UserId { get; set; }
            }

            public sealed class Thing
            {
                public Guid Id { get; set; }
                public string Name { get; set; } = "";
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "thing " + thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingStore { }

            public sealed class ThingController
            {
                public ThingController(ThingStore store) { Store = store; }

                public ThingStore Store { get; }

                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.read",
                    Description = "Read one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read(
                    [CurrentUser] Guid userId,
                    [ApiParam("{DESCRIPTION}"{VOCABULARY})] string? phase)
                {
                    return Task.FromResult(Neemle.ApiLite.Outcome<Thing>.Ok(new Thing { Name = phase ?? "" }));
                }
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "an entry so the register is never empty", [Opt("q", "what to search for")]),
                };
            }
        }
        """;
}
