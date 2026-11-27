using System;
using System.IO;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class NumberPlaceholderTests
{

    [Fact(DisplayName = "a description renders {Name} as the whole-number constant NumbersFrom owns")]
    public void The_placeholder_renders_the_constant()
    {
        var doc = OpenApi(
            """Read([ApiParam("Default {DefaultMinutes}, maximum {MaxMinutes}.", NumbersFrom = typeof(Limits))] int? minutes)""",
            "public static class Limits { public const int DefaultMinutes = 30; public const int MaxMinutes = 30; }");

        Assert.Contains(Described("Default 30, maximum 30."), doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the const stays the only place the number is written — changing it rewrites the SENTENCE too")]
    public void Changing_the_constant_rewrites_the_sentence()
    {
        const string declaration =
            """Read([ApiParam("at most {MaxMinutes} minutes.", NumbersFrom = typeof(Limits))] int? minutes)""";

        Assert.Contains(
            Described("at most 30 minutes."),
            OpenApi(declaration, "public static class Limits { public const int MaxMinutes = 30; }"),
            StringComparison.Ordinal);
        Assert.Contains(
            Described("at most 45 minutes."),
            OpenApi(declaration, "public static class Limits { public const int MaxMinutes = 45; }"),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the sign is prose and the magnitude is derived, so -{Max} publishes the negated ceiling")]
    public void A_negated_bound_needs_no_second_constant()
    {
        var doc = OpenApi(
            """Read([ApiParam("any value down to -{MaxMinutes} releases.", NumbersFrom = typeof(Limits))] int? minutes)""",
            "public static class Limits { public const int MaxMinutes = 30; }");

        Assert.Contains(Described("any value down to -30 releases."), doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the rendered sentence is what the generated MCP catalogue entry publishes as the hint")]
    public void The_rendered_sentence_reaches_the_mcp_hint()
    {
        var generated = EmitMcp(McpFixture(
            description: "AT MOST {MaxLabelChars} CHARACTERS.", numbers: "typeof(Limits)"));

        Assert.Contains(
            "new(\"phase\", \"string\", false, \"AT MOST 120 CHARACTERS.\", false, null)",
            generated, StringComparison.Ordinal);
        Assert.DoesNotContain("{MaxLabelChars}", generated, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a {Name} on a parameter that declares no NumbersFrom is refused, naming the placeholder")]
    public void A_placeholder_with_no_source_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {MaxLabelChars} characters", numbers: null)));

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'{MaxLabelChars}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("NumbersFrom", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a {Name} the NumbersFrom type does not declare is refused, listing what it does declare")]
    public void An_unknown_constant_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {NoSuchBound} characters", numbers: "typeof(Limits)")));

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'{NoSuchBound}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("names no member of", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("MaxLabelChars", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a member that is not a compile-time constant is refused — a run-time value has nothing to render")]
    public void A_member_that_is_not_constant_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {Computed} characters", numbers: "typeof(Limits)")));

        Assert.Contains("'{Computed}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("a static field", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("rather than a compile-time constant", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a property is refused for the same reason a static readonly field is")]
    public void A_property_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {Derived} characters", numbers: "typeof(Limits)")));

        Assert.Contains("'{Derived}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("a property", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a const string is refused and told to use '+', which the language already folds")]
    public void A_string_constant_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "the label is {LabelName} here", numbers: "typeof(Limits)")));

        Assert.Contains("'{LabelName}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("const string", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("concatenates into this declaration with '+'", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a non-whole-number constant is refused — its spelling is a choice the reader cannot see")]
    public void A_fractional_constant_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {Ratio} of them", numbers: "typeof(Limits)")));

        Assert.Contains("'{Ratio}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("WHOLE NUMBER", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a NumbersFrom no placeholder reads is refused — a source nothing names publishes nothing")]
    public void A_source_nothing_renders_from_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "prose with no placeholder at all", numbers: "typeof(Limits)")));

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("renders no constant from it", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "NumbersFrom written and left empty is refused rather than ignored")]
    public void A_NumbersFrom_naming_no_type_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "at most {MaxLabelChars} characters", numbers: "null")));

        Assert.Contains("without naming a type", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a NumbersFrom that shadows the reserved {values} spelling is refused, not silently ranked")]
    public void A_source_shadowing_the_reserved_word_is_a_build_error()
    {
        var reported = OnlyMcp(DiagnoseMcp(McpFixture(
            description: "one of {values} only", numbers: "typeof(Shadowing)", vocabulary: "typeof(Phase)")));

        Assert.Contains("RESERVED", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Shadowing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the REST/OpenAPI half refuses the same unresolvable placeholder, from the same rendering")]
    public void The_rest_generator_refuses_the_same_placeholder()
    {
        var reported = Only(Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("at most {NoSuchBound} of them", NumbersFrom = typeof(Limits))] int? minutes)""",
            "public static class Limits { public const int MaxMinutes = 30; }")));

        Assert.Contains("'{NoSuchBound}'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("names no member of", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a resolvable placeholder on an MCP-only action raises nothing")]
    public void A_resolved_number_on_an_mcp_only_action_is_accepted()
    {
        var diagnostics = Diagnose(Probe("""[McpTool("thing.read")]""",
            """Read([ApiParam("at most {MaxMinutes} minutes", NumbersFrom = typeof(Limits))] int? minutes)""",
            "public static class Limits { public const int MaxMinutes = 30; }"));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }


    private static string Described(string value) => "\\\"description\\\":\\\"" + value + "\\\"";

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

        namespace NumberProbe;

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
            "NumberProbe", source, References, uniqueName: false, parseOptions: CSharpParseOptions.Default);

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
        GeneratorCompileHarness.Compile("NumberMcp", source, Framework);

    private static readonly MetadataReference[] Framework = GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true);

    private static string McpFixture(string description, string? numbers, string? vocabulary = null) =>
        McpFixtureTemplate
            .Replace("{DESCRIPTION}", description, StringComparison.Ordinal)
            .Replace("{NUMBERS}", numbers is null ? "" : ", NumbersFrom = " + numbers, StringComparison.Ordinal)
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
                public Type? NumbersFrom { get; set; }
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

        namespace NumberMcp
        {
            public enum Phase { open, closed, archived }

            public static class Limits
            {
                public const int MaxLabelChars = 120;
                public const int MaxMinutes = 30;
                public const string LabelName = "holderLabel";
                public const double Ratio = 0.5;
                public static readonly int Computed = 4 + 4;
                public static int Derived => 9;
            }

            public static class Shadowing
            {
                public const int values = 3;
            }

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
                    [ApiParam("{DESCRIPTION}"{NUMBERS}{VOCABULARY})] string? phase)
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
