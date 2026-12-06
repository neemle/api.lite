using System;
using System.IO;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class BodyMemberProseTests
{
    [Fact(DisplayName = "AC1 a body-DTO member's [ApiParam] description IS the published hint for the argument it binds")]
    public void A_body_member_publishes_its_description()
    {
        var entry = Catalogue(Emit(Fixture(
            member: """[property: ApiParam("active|completed|abandoned|superseded")] string? Status""")));

        Assert.Contains(
            "new(\"status\", \"string\", false, \"active|completed|abandoned|superseded\", false, null)",
            entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 the hint survives character for character — a description is relocated, never reworded")]
    public void A_body_members_prose_is_copied_byte_for_byte()
    {
        const string prose =
            "yyyy-MM-dd — the deadline; omit to leave it unchanged. Refused if it would fall before the start "
            + "date, with both values echoed";

        var entry = Catalogue(Emit(Fixture(member: $"""[property: ApiParam("{prose}")] string? Status""")));

        Assert.Contains(
            Compact($"new(\"status\", \"string\", false, \"{prose}\", false, null)"), Compact(entry),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a body member with no [ApiParam] still publishes no hint, so silence stays expressible")]
    public void A_body_member_without_prose_publishes_no_hint()
    {
        var entry = Catalogue(Emit(Fixture(member: "string? Status")));

        Assert.Contains("new(\"status\", \"string\", false, null, false, null)", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC2 a description that cannot be RENDERED is refused naming the tool and the member")]
    public void An_unrenderable_description_is_refused_by_name()
    {
        var reported = Only(
            Diagnostics(Fixture(member: """[property: ApiParam("one of {kinds}")] string? Status""")),
            "APILITE007");

        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Status'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("FxBody.ThingPatch", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("cannot be rendered", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC2 a CONSTRAINT on a body member is refused naming the tool and the member — nothing would enforce it")]
    [InlineData("""[property: ApiParam("the status", MaxLength = 12)] string? Status""")]
    [InlineData("""[property: ApiParam("the status", MinLength = 2)] string? Status""")]
    [InlineData("""[property: ApiParam("the status", Format = "uuid")] string? Status""")]
    [InlineData("""[property: ApiParam("the status", Values = new[] { "active" })] string? Status""")]
    [InlineData("""[property: ApiParam("the status", Single = true)] string? Status""")]
    public void A_constraint_on_a_body_member_is_refused(string member)
    {
        var reported = Only(Diagnostics(Fixture(member)), "APILITE007");

        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Status'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("nothing anywhere would enforce it", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC2 an EMPTY description on a body member is refused — it is the no-op this attribute removes")]
    public void An_empty_description_on_a_body_member_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(member: """[property: ApiParam("")] string? Status""")), "APILITE007");

        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Status'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("says NOTHING", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC3 prose on a shape NO [McpTool] binds is refused by name, not compiled into silence")]
    public void Prose_no_tool_binds_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                member: "string? Status",
                extra: """public sealed record Unbound([property: ApiParam("read by nobody")] string? Note);""")),
            "APILITE014");

        Assert.Contains("FxBody.Unbound", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Note", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("compile and publish nothing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC3 prose on a shape whose tool still HAND-DECLARES its entry is refused — the hand-written hint wins")]
    public void Prose_a_hand_declared_tool_would_drop_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(
                member: """[property: ApiParam("the status this write moves the plan to")] string? Status""",
                described: false)),
            "APILITE014");

        Assert.Contains("FxBody.ThingPatch", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Status", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("hand-written hint wins", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC3 a described tool that binds the shape clears the check — the rule is reachability, not a ban")]
    public void Prose_a_described_tool_binds_is_accepted()
    {
        var diagnostics = Diagnostics(Fixture(
            member: """[property: ApiParam("the status this write moves the plan to")] string? Status"""));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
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

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static string Catalogue(string generated)
    {
        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated catalogue was emitted at all:\n{generated}");
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("FxBody", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(string member, string extra = "", bool described = true) =>
        FixtureTemplate
            .Replace("{MEMBER}", member, StringComparison.Ordinal)
            .Replace("{EXTRA}", extra, StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", described ? """Description = "update one thing",""" : "", StringComparison.Ordinal)
            .Replace("{HANDWRITTEN}", described ? "" : """("thing.update", "update one thing", [Opt("status")]),""",
                StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Collections.Generic;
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
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
            public sealed class ApiParamAttribute : Attribute
            {
                public ApiParamAttribute(string description) { Description = description; }
                public ApiParamAttribute() { Description = ""; }
                public string Description { get; }
                public bool Single { get; set; }
                public string[] Values { get; set; } = new string[0];
                public Type? ValuesFrom { get; set; }
                public int MinLength { get; set; }
                public int MaxLength { get; set; }
                public double Minimum { get; set; }
                public double Maximum { get; set; }
                public string Format { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentPatAttribute : Attribute { }
        }

        namespace System.Text.Json.Serialization
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class JsonSerializableAttribute : Attribute
            {
                public JsonSerializableAttribute(Type type) { Registered = type; }
                public Type Registered { get; }
            }
        }

        namespace Neemle.ApiLite
        {
            public sealed class Outcome<T> { }

            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static string? Str(object a, string name) => null;
            }
        }

        namespace FxBody
        {
            {EXTRA}

            public sealed record ThingPatch({MEMBER});

            public sealed class Thing
            {
                public Guid Id { get; set; }
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    {DESCRIPTION}
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update(ThingPatch patch) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    object token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    {HANDWRITTEN}
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
