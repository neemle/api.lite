using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpDeclaredRequiredArgumentTests
{
    [Fact(DisplayName = "an argument whose parameter is NULLABLE can still be declared REQUIRED, and that is "
                        + "what the generated catalogue publishes")]
    public void A_declared_required_argument_is_published_required()
    {
        var entry = Catalogue(Emit(Fixture(required: """"Required = ["slug"]"""")));

        Assert.Contains("new(\"slug\", \"string\", true, \"the slug to read\", false, null)", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the same parameter without the declaration is published OPTIONAL, so the declaration is "
                        + "what moved the flag and not the parameter's type")]
    public void The_same_parameter_undeclared_is_published_optional()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains("new(\"slug\", \"string\", false, \"the slug to read\", false, null)", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Required naming an argument the wrapper binds nothing from fails the build, naming the "
                        + "tool and the argument")]
    public void Required_naming_an_unbound_argument_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(required: """"Required = ["chapter"]"""")), "APILITE007");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("slug", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Required naming an argument its own binding already requires fails the build rather "
                        + "than restating it")]
    public void Required_naming_an_already_required_argument_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(slug: "string slug", required: """"Required = ["slug"]"""")), "APILITE007");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("slug", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("not nullable", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Required declaring one argument twice fails the build")]
    public void Required_declaring_one_argument_twice_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(required: """"Required = ["slug", "slug"]"""")), "APILITE007");

        Assert.Contains("slug", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("twice", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Required entry with no argument name fails the build")]
    public void Required_with_a_blank_entry_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(required: """"Required = ["  "]"""")), "APILITE007");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("no argument name", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Required on a tool whose entry is still hand-written in the register fails the build, "
                        + "because nothing it says would reach tools/list")]
    public void Required_on_a_hand_written_tool_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(described: false, registered: true, required: """"Required = ["slug"]"""")),
            "APILITE009");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Required", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("hand-written", reported.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "each alias spelling of one parameter publishes its OWN hint")]
    public void An_alias_publishes_its_own_hint()
    {
        var entry = Catalogue(Emit(Fixture(
            arguments: """"Arguments = ["slug = slug | chapter"]"""",
            aliasHints: """"AliasHints = ["chapter = legacy alias of slug; slug wins when both are given"]"""")));

        Assert.Contains(
            Compact("new(\"slug\", \"string\", false, \"the slug to read\", false,"), Compact(entry),
            StringComparison.Ordinal);
        Assert.Contains(
            Compact("new(\"chapter\", \"string\", false, \"legacy alias of slug; slug wins when both are given\", "
                + "false,"),
            Compact(entry), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "each alias spelling of one parameter publishes its OWN required flag")]
    public void An_alias_publishes_its_own_required_flag()
    {
        var entry = Catalogue(Emit(Fixture(
            arguments: """"Arguments = ["slug = slug | chapter"]"""",
            aliasHints: """"AliasHints = ["chapter = legacy alias of slug"]"""",
            required: """"Required = ["slug"]"""")));

        Assert.Contains(
            "new(\"slug\", \"string\", true, \"the slug to read\", false, new string[] { \"chapter\" })",
            entry, StringComparison.Ordinal);
        Assert.Contains(
            "new(\"chapter\", \"string\", false, \"legacy alias of slug\", false, new string[] { \"slug\" })",
            entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "every spelling of a slot records the OTHERS, so a required spelling can be satisfied "
                        + "by the alias a caller actually sent")]
    public void Every_spelling_records_the_others()
    {
        var entry = Catalogue(Emit(Fixture(arguments: """"Arguments = ["slug = slug | chapter"]"""")));

        Assert.Contains("new string[] { \"chapter\" }", entry, StringComparison.Ordinal);
        Assert.Contains("new string[] { \"slug\" }", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AliasHints on the ONLY spelling of a parameter fails the build — that sentence belongs "
                        + "on the parameter, as [ApiParam]")]
    public void Alias_hints_on_a_sole_spelling_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(aliasHints: """"AliasHints = ["slug = something else entirely"]"""")), "APILITE007");

        Assert.Contains("slug", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("ONLY spelling", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("[ApiParam]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an AliasHints entry that repeats the [ApiParam] sentence fails the build")]
    public void Alias_hints_repeating_the_parameter_prose_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["slug = slug | chapter"]"""",
                aliasHints: """"AliasHints = ["chapter = the slug to read"]"""")),
            "APILITE007");

        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("character for character", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AliasHints naming a spelling the wrapper binds nothing from fails the build")]
    public void Alias_hints_naming_an_unbound_spelling_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(aliasHints: """"AliasHints = ["chapter = a spelling nothing reads"]"""")),
            "APILITE007");

        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("no argument", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an AliasHints entry that is not '<argument> = <hint>' fails the build")]
    public void Alias_hints_without_a_separator_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(aliasHints: """"AliasHints = ["chapter is the legacy spelling"]"""")), "APILITE007");

        Assert.Contains("chapter is the legacy spelling", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an AliasHints entry with an empty hint fails the build")]
    public void Alias_hints_with_no_prose_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["slug = slug | chapter"]"""",
                aliasHints: """"AliasHints = ["chapter =   "]"""")),
            "APILITE007");

        Assert.Contains("EMPTY hint", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AliasHints describing one spelling twice fails the build")]
    public void Alias_hints_declared_twice_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["slug = slug | chapter"]"""",
                aliasHints: """"AliasHints = ["chapter = one sentence", "chapter = another"]"""")),
            "APILITE007");

        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("twice", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AliasHints on a tool whose entry is still hand-written in the register fails the build")]
    public void Alias_hints_on_a_hand_written_tool_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                described: false, registered: true,
                arguments: """"Arguments = ["slug = slug | chapter"]"""",
                aliasHints: """"AliasHints = ["chapter = legacy alias of slug"]"""")),
            "APILITE009");

        Assert.Contains("AliasHints", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("hand-written", reported.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a required argument that was not sent is refused, naming the tool and the argument")]
    public void An_absent_required_argument_is_refused_by_name()
    {
        var refusal = McpArgumentValidation.ValidateRequired(
            "thing.get", [new("scopeId"), new("key")], Sent(("scopeId", "string")));

        Assert.NotNull(refusal);
        Assert.Contains("thing.get", refusal, StringComparison.Ordinal);
        Assert.Contains("'key'", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("'scopeId'", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an argument sent as JSON null counts as ABSENT, so null is no way past the refusal")]
    public void A_null_required_argument_counts_as_absent()
    {
        var nulled = McpArgumentValidation.ValidateRequired(
            "thing.get", [new("key")], Sent(("key", "null")));
        var absent = McpArgumentValidation.ValidateRequired("thing.get", [new("key")], Sent());

        Assert.NotNull(nulled);
        Assert.Equal(absent, nulled, StringComparer.Ordinal);
    }

    [Fact(DisplayName = "an ALIAS the caller really sent satisfies the required spelling, so publishing one "
                        + "spelling required does not break the other")]
    public void An_alias_satisfies_the_required_spelling()
    {
        IReadOnlyList<McpArgumentValidation.McpRequiredArgument> required =
            [new("slug", ["chapter"])];

        Assert.Null(McpArgumentValidation.ValidateRequired("doc.read", required, Sent(("chapter", "string"))));
        Assert.Null(McpArgumentValidation.ValidateRequired("doc.read", required, Sent(("slug", "string"))));

        var neither = McpArgumentValidation.ValidateRequired("doc.read", required, Sent());
        Assert.NotNull(neither);
        Assert.Contains("'slug' (or its alias 'chapter')", neither, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a call carrying every required argument is not refused here")]
    public void A_complete_call_is_not_refused()
    {
        Assert.Null(McpArgumentValidation.ValidateRequired(
            "thing.get", [new("scopeId"), new("key")], Sent(("scopeId", "string"), ("key", "string"))));
    }

    private static IEnumerable<KeyValuePair<string, string>> Sent(params (string Name, string Kind)[] supplied) =>
        supplied.Select(x => new KeyValuePair<string, string>(x.Name, x.Kind));

    private static string Catalogue(string generated)
    {
        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated catalogue was emitted at all:\n{generated}");
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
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
        GeneratorCompileHarness.Compile("RequiredFixture", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true);

    private static string Fixture(
        string slug = "string? slug",
        string arguments = "",
        string aliasHints = "",
        string required = "",
        bool described = true,
        bool registered = false)
    {
        var declarations = new[] { arguments, aliasHints, required }.Where(x => x.Length > 0).ToList();
        return FixtureTemplate
            .Replace("{SLUG}", slug, StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", described ? "Description = \"Read one thing\"," : "", StringComparison.Ordinal)
            .Replace("{DECLARATIONS}",
                declarations.Count == 0 ? "" : ",\n            " + string.Join(",\n            ", declarations),
                StringComparison.Ordinal)
            .Replace("{REGISTERED}",
                registered ? """("thing.read", "the hand-written entry", [Opt("slug"), Opt("chapter"), Opt("scopeId")]),""" : "",
                StringComparison.Ordinal);
    }

    private const string FixtureTemplate = """"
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
                public string Description { get; set; } = "";
                public string Mask { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string[] Arguments { get; set; } = new string[0];
                public string[] AliasHints { get; set; } = new string[0];
                public string[] Required { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class ApiParamAttribute : Attribute
            {
                public ApiParamAttribute(string description) { Description = description; }
                public ApiParamAttribute() { Description = ""; }
                public string Description { get; }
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

                public static Guid? GidN(JsonElement a, string name) => null;
            }
        }

        namespace RequiredFixture
        {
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

            public sealed class ThingController
            {
                public ThingController() { }

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.read",
                    {DESCRIPTION}
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson){DECLARATIONS})]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read(
                    [CurrentUser] Guid userId,
                    [ApiParam("the slug to read")] {SLUG},
                    [ApiParam("scope UUID")] Guid? scopeId)
                {
                    return Task.FromResult(Neemle.ApiLite.Outcome<Thing>.Ok(new Thing { Name = slug ?? "" }));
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

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    {REGISTERED}
                    ("other.tool", "an entry so the register is never empty", [Opt("q", "what to search for")]),
                };
            }
        }
        """";
}
