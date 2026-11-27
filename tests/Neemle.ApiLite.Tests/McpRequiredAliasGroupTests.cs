using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpRequiredAliasGroupTests
{
    [Fact(DisplayName = "a declared alias GROUP publishes NEITHER spelling required, even though the parameter's "
                        + "own type derives required for both")]
    public void A_group_demotes_every_spelling_the_parameter_type_would_have_required()
    {
        var entry = Catalogue(Emit(Fixture(
            id: "Guid id",
            arguments: """"Arguments = ["id = id | thingId"]"""",
            groups: """"RequiredGroups = ["id | thingId"]"""")));

        Assert.Contains(
            "new(\"id\", \"string\", false, \"the thing to read\", false, new string[] { \"thingId\" }, GroupRequired: true)",
            entry, StringComparison.Ordinal);
        Assert.Contains(
            "new(\"thingId\", \"string\", false, \"an alias of id\", false, new string[] { \"id\" }),",
            entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the SAME parameter without the group publishes BOTH spellings required — the "
                        + "declaration is what moved the flags and not the parameter's type")]
    public void The_same_parameter_without_a_group_publishes_both_spellings_required()
    {
        var entry = Catalogue(Emit(Fixture(
            id: "Guid id",
            arguments: """"Arguments = ["id = id | thingId"]"""")));

        Assert.Contains(
            "new(\"id\", \"string\", true, \"the thing to read\", false, new string[] { \"thingId\" }),",
            entry, StringComparison.Ordinal);
        Assert.Contains(
            "new(\"thingId\", \"string\", true, \"an alias of id\", false, new string[] { \"id\" }),",
            entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "exactly ONE spelling of a group anchors the obligation, so a group is enforced once "
                        + "rather than once per spelling")]
    public void One_spelling_anchors_the_group()
    {
        var entry = Catalogue(Emit(Fixture(
            id: "Guid id",
            arguments: """"Arguments = ["id = id | thingId"]"""",
            groups: """"RequiredGroups = ["id | thingId"]"""")));

        Assert.Equal(1, Occurrences(entry, "GroupRequired: true"));
    }

    [Fact(DisplayName = "a group of ONE spelling fails the build and names Required as the declaration that "
                        + "was actually meant")]
    public void A_group_of_one_spelling_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(groups: """"RequiredGroups = ["id"]"""")), "APILITE007");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("1 spelling(s)", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Required", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a group naming a spelling nothing binds fails the build, naming the tool and the "
                        + "argument")]
    public void A_group_naming_an_unbound_spelling_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(groups: """"RequiredGroups = ["id | chapter"]"""")), "APILITE007");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("chapter", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("binds no argument from", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a group over spellings of TWO different parameters fails the build")]
    public void A_group_spanning_two_parameters_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(groups: """"RequiredGroups = ["id | projectId"]"""")), "APILITE007");

        Assert.Contains("DIFFERENT parameters", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("id", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("projectId", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a group that misses one of its parameter's spellings fails the build — that spelling "
                        + "would bind the value and still be refused")]
    public void A_group_that_does_not_cover_every_spelling_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["id = id | thingId | thing_id"]"""",
                aliasHints: """"AliasHints = ["thingId = an alias of id", "thing_id = a snake_case alias of id"]"""",
                groups: """"RequiredGroups = ["id | thingId"]"""")),
            "APILITE007");

        Assert.Contains("thing_id", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Name every spelling", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a spelling named twice inside one group fails the build")]
    public void A_spelling_repeated_inside_one_group_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["id = id | thingId"]"""",
                groups: """"RequiredGroups = ["id | id | thingId"]"""")),
            "APILITE007");

        Assert.Contains("'id' twice", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a spelling named by TWO groups fails the build")]
    public void A_spelling_in_two_groups_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["id = id | thingId"]"""",
                groups: """"RequiredGroups = ["id | thingId", "id | projectId"]"""")),
            "APILITE007");

        Assert.Contains("two different groups", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("id", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a spelling named by BOTH Required and RequiredGroups fails the build — one publishes "
                        + "it in the schema and the other deliberately does not")]
    public void A_spelling_in_both_required_and_a_group_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                arguments: """"Arguments = ["id = id | thingId"]"""",
                required: """"Required = ["id"]"""",
                groups: """"RequiredGroups = ["id | thingId"]"""")),
            "APILITE007");

        Assert.Contains("BOTH Required and RequiredGroups", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'id'", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "RequiredGroups on a tool whose entry is still hand-written in the register fails the "
                        + "build, because nothing it says would reach tools/list")]
    public void A_group_on_a_hand_written_tool_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                described: false, registered: true,
                arguments: """"Arguments = ["id = id | thingId"]"""",
                groups: """"RequiredGroups = ["id | thingId"]"""")),
            "APILITE009");

        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("RequiredGroups", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("no Description", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a group obligation is refused when NO spelling was sent, and the refusal names every "
                        + "spelling that would have satisfied it")]
    public void A_group_with_no_spelling_sent_is_refused()
    {
        IReadOnlyList<McpArgumentValidation.McpRequiredArgument> groups = [new("id", ["thingId"])];

        var refusal = McpArgumentValidation.ValidateRequiredGroup("thing.read", groups, Sent());

        Assert.NotNull(refusal);
        Assert.Contains("thing.read", refusal, StringComparison.Ordinal);
        Assert.Contains("'id' (or its alias 'thingId')", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ANY one spelling satisfies the group, so neither the canonical name nor the alias is "
                        + "refused on its own")]
    public void A_group_with_any_one_spelling_sent_is_accepted()
    {
        IReadOnlyList<McpArgumentValidation.McpRequiredArgument> groups = [new("id", ["thingId"])];

        Assert.Null(McpArgumentValidation.ValidateRequiredGroup("thing.read", groups, Sent(("id", "string"))));
        Assert.Null(McpArgumentValidation.ValidateRequiredGroup("thing.read", groups, Sent(("thingId", "string"))));
        Assert.Null(McpArgumentValidation.ValidateRequiredGroup(
            "thing.read", groups, Sent(("id", "string"), ("thingId", "string"))));
    }

    [Fact(DisplayName = "a spelling sent as JSON null counts as ABSENT for a group too, so null is no way past "
                        + "the obligation")]
    public void A_null_spelling_does_not_satisfy_a_group()
    {
        IReadOnlyList<McpArgumentValidation.McpRequiredArgument> groups = [new("id", ["thingId"])];

        var nulled = McpArgumentValidation.ValidateRequiredGroup(
            "thing.read", groups, Sent(("id", "null"), ("thingId", "null")));
        var absent = McpArgumentValidation.ValidateRequiredGroup("thing.read", groups, Sent());

        Assert.NotNull(nulled);
        Assert.Equal(absent, nulled, StringComparer.Ordinal);
    }

    [Fact(DisplayName = "the group refusal does NOT claim tools/list advertised the spellings as required, "
                        + "because it deliberately does not")]
    public void The_group_refusal_says_what_the_schema_actually_publishes()
    {
        var refusal = McpArgumentValidation.ValidateRequiredGroup(
            "thing.read", [new("id", ["thingId"])], Sent())!;

        Assert.Contains("marks NEITHER required", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("tools/list publishes these as required", refusal, StringComparison.Ordinal);
    }

    private static IEnumerable<KeyValuePair<string, string>> Sent(params (string Name, string Kind)[] supplied) =>
        supplied.Select(x => new KeyValuePair<string, string>(x.Name, x.Kind));

    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var at = haystack.IndexOf(needle, StringComparison.Ordinal);
             at >= 0;
             at = haystack.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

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
        GeneratorCompileHarness.Compile("AliasGroupFixture", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(dependencyInjection: true);

    private static string Fixture(
        string id = "Guid? id",
        string arguments = "",
        string aliasHints = """"AliasHints = ["thingId = an alias of id"]"""",
        string required = "",
        string groups = "",
        bool described = true,
        bool registered = false)
    {
        var declarations = new[] { arguments, aliasHints, required, groups }.Where(x => x.Length > 0).ToList();
        if (arguments.Length == 0) declarations.Remove(aliasHints);
        return FixtureTemplate
            .Replace("{ID}", id, StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", described ? "Description = \"Read one thing\"," : "", StringComparison.Ordinal)
            .Replace("{DECLARATIONS}",
                declarations.Count == 0 ? "" : ",\n            " + string.Join(",\n            ", declarations),
                StringComparison.Ordinal)
            .Replace("{REGISTERED}",
                registered
                    ? """("thing.read", "the hand-written entry", [Opt("id"), Opt("thingId"), Opt("projectId")]),"""
                    : "",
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
                public string[] Arguments { get; set; } = new string[0];
                public string[] AliasHints { get; set; } = new string[0];
                public string[] Required { get; set; } = new string[0];
                public string[] RequiredGroups { get; set; } = new string[0];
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
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null, bool GroupRequired = false);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static Guid? GidN(JsonElement a, string name) => null;
            }
        }

        namespace AliasGroupFixture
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

                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.read",
                    {DESCRIPTION}
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson){DECLARATIONS})]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read(
                    [CurrentUser] Guid userId,
                    [ApiParam("the thing to read")] {ID},
                    [ApiParam("project UUID")] Guid? projectId)
                {
                    return Task.FromResult(Neemle.ApiLite.Outcome<Thing>.Ok(new Thing()));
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
                    {REGISTERED}
                    ("other.tool", "an entry so the register is never empty", [Opt("q", "what to search for")]),
                };
            }
        }
        """";
}
