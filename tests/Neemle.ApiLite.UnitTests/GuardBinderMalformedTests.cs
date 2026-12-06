using System;
using System.IO;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class GuardBinderMalformedTests
{
    private const string Own = "batchId must be a GUID or an empty string to clear";

    [Fact(DisplayName = "a guard-bound slot answers the literal ITS TOOL declared, not the helper's own wording")]
    public void A_declared_literal_replaces_the_helpers_wording()
    {
        var body = Wrapper(Emit(Fixture(malformed: $""", Malformed = ["batchId = {Own}"]""")), "ThingUpdateTool");

        Assert.Contains(
            Compact($"return global::Neemle.ApiLite.McpWire.ToolError(__id, \"{Own}\""), Compact(body),
            StringComparison.Ordinal);
        Assert.Contains("OutcomeErrorKind.Validation", body, StringComparison.Ordinal);
        Assert.Contains("out _))", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "without a declared literal a guard-bound slot still answers in the helper's own wording")]
    public void The_helpers_wording_is_still_the_default()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        var refusal = System.Text.RegularExpressions.Regex.Match(
            body,
            @"if \(!global::Neemle.ApiLite\.McpArgs\.TryClearableGuid\(__a, ""batchId"", out var (__k\d+), out var (__g\d+)\)\)\s*\{\s*"
            + @"return global::Neemle.ApiLite\.McpWire\.ToolError\(__id, \2\);\s*\}");

        Assert.True(refusal.Success, $"the clearable binder must still hand back its own wording by default:\n{body}");
    }

    [Fact(DisplayName = "a declared literal never reaches the OTHER guard slot, which keeps its own wording")]
    public void One_declared_literal_does_not_leak_onto_a_sibling_slot()
    {
        var body = Wrapper(Emit(Fixture(malformed: $""", Malformed = ["batchId = {Own}"]""")), "ThingUpdateTool");

        Assert.Contains(
            "global::Neemle.ApiLite.McpArgs.TryClearableInteger(__a, \"estimate\", out var", body, StringComparison.Ordinal);
        var points = body[body.IndexOf("estimate", StringComparison.Ordinal)..];
        Assert.DoesNotContain(Own, points[..points.IndexOf(';')], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a guard-bound slot may carry a declared literal while staying OPTIONAL in the catalogue")]
    public void A_guard_slot_with_a_literal_is_not_forced_required()
    {
        var (diagnostics, generated) = Run(HandDeclared($""", Malformed = ["batchId = {Own}"]"""));

        Assert.True(diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "a guard binder answers ABSENT as one of its legal states, so its literal is only ever reached by a "
            + "value the caller really sent — declaring the argument required must NOT be forced: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Contains("ThingUpdateTool", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a NON-guard optional slot carrying a declared literal is still a named compile-time refusal")]
    public void An_unreachable_literal_is_still_refused_by_name()
    {
        var reported = Diagnostics(Fixture(malformed: """, Malformed = ["note = note was unreadable"]"""))
            .Where(d => d.Id == "APILITE007").ToList();

        Assert.True(reported.Count == 1, "expected exactly one APILITE007, got " + reported.Count);
        Assert.Contains("note", reported[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("no binding in this wrapper can ever return", reported[0].GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declared literal that repeats the Mask is refused, guard-bound or not")]
    public void A_literal_that_repeats_the_mask_is_refused()
    {
        var reported = Diagnostics(
                Fixture(malformed: """, Malformed = ["batchId = Thing not found or access denied"]"""))
            .Where(d => d.Id == "APILITE007").ToList();

        Assert.True(reported.Count == 1, "expected exactly one APILITE007, got " + reported.Count);
        Assert.Contains("repeats the Mask", reported[0].GetMessage(), StringComparison.Ordinal);
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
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
        GeneratorCompileHarness.Compile("FxGuard", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(string malformed = "") =>
        FixtureTemplate
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", "Description = \"update one thing\",", StringComparison.Ordinal)
            .Replace("{HANDDECLARED}", "", StringComparison.Ordinal);

    private static string HandDeclared(string malformed) =>
        FixtureTemplate
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal)
            .Replace("{DESCRIPTION}", "", StringComparison.Ordinal)
            .Replace(
                "{HANDDECLARED}",
                """("thing.update", "update one thing", [Req("id"), Opt("batchId"), OptInt("estimate"), Opt("note")]),""",
                StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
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
                public string[] Malformed { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }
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

            public enum ClearableState { Unchanged = 0, Cleared = 1, Set = 2 }

            public readonly struct Clearable<T> where T : struct
            {
                public ClearableState State { get; }
                public T? Value { get; }
            }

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
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
                public static int? IntN(object a, string name) => null;
                public static bool TryClearableGuid(object a, string name, out Clearable<System.Guid> value, out string error) { value = default; error = ""; return true; }
                public static bool TryClearableInteger(object a, string name, out Clearable<int> value, out string error) { value = default; error = ""; return true; }
            }
        }

        namespace FxGuard
        {
            public sealed class Thing
            {
                public Guid Id { get; set; }
                public Guid TenantId { get; set; }
                public Guid ScopeId { get; set; }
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
                    Serialized = typeof(ThingJson){MALFORMED})]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update(
                    [CurrentUser] Guid userId, Guid id, Clearable<Guid> batchId, Clearable<int> estimate,
                    string? note) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Guid patId, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);
                private static Arg OptInt(string n, string? hint = null) => new(n, "integer", false, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    {HANDDECLARED}
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
