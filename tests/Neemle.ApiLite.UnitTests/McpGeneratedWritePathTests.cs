using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpGeneratedWritePathTests
{
    private const string Wire = "global::Neemle.ApiLite.McpWire";

    private const string Args = "global::Neemle.ApiLite.McpArgs";

    [Fact(DisplayName = "the generated write path records the activity row the hand-written arm recorded, and only on the OK path")]
    public void The_write_path_audits_after_the_stamp_and_before_the_render()
    {
        var body = Compact(Wrapper(Emit(Fixture()), "ThingUpdateTool"));

        var collapse = body.IndexOf(
            Compact("global::Neemle.ApiLite.OutcomeErrorKind.NotFound"), StringComparison.Ordinal);
        var unwrap = body.IndexOf(Compact("__outcome.Value is not {  } __v"), StringComparison.Ordinal);
        var stamp = body.IndexOf(Compact("Stamp(__v.TenantId, __v.ScopeId)"), StringComparison.Ordinal);
        var audit = body.IndexOf(
            Compact("Audit(__pat, __v.TenantId, __v.ScopeId, \"thing\", __v.Id, \"updated\")"),
            StringComparison.Ordinal);
        var render = body.IndexOf(Compact($"return {Wire}.ToolText("), StringComparison.Ordinal);

        Assert.True(collapse >= 0, $"no denial collapse was emitted at all:\n{body}");
        Assert.True(audit >= 0, $"no Audit call was emitted at all:\n{body}");
        Assert.True(collapse < unwrap, "a denied or absent row must be answered BEFORE the OK value is unwrapped");
        Assert.True(unwrap < stamp, "the tenant stamp must come from an OK value, never from a denied call");
        Assert.True(stamp < audit, "the request-log stamp must be in place before the activity row is written");
        Assert.True(audit < render, "the activity row must be written before the answer is rendered");
    }

    [Fact(DisplayName = "every catalogue argument kind binds through the ONE runtime helper that already reads it")]
    public void Each_argument_kind_binds_through_its_runtime_helper()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains($"{Args}.GidN(__a, \"id\")", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.Str(__a, \"title\")", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.IntN(__a, \"position\")", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.DblN(__a, \"weight\")", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.BoolN(__a, \"pinned\")", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.TryStrSet(__a, \"labels\", out var", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.TryDate(__a, \"startDate\", out var", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the only unqualified names a wrapper leaves on the host are the ones that reach host instance state")]
    public void Only_the_host_concerns_are_left_unqualified()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains("        Stamp(__v.TenantId", body, StringComparison.Ordinal);
        Assert.Contains("await Audit(__pat,", body, StringComparison.Ordinal);

        foreach (var envelope in new[] { " ToolError(", " ToolText(", " BuildToolErrorEnvelope(" })
            Assert.DoesNotContain(envelope, body, StringComparison.Ordinal);
        foreach (var reader in new[] { " GidN(", " Str(", " IntN(", " DblN(", " BoolN(", " TryStrSet(", "!TryDate(" })
            Assert.DoesNotContain(reader, body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the wrapper resolves its controller's dependencies from the request scope, not from the host's own constructor")]
    public void The_controller_is_built_from_the_request_scope()
    {
        var generated = Emit(Fixture());
        var body = Wrapper(generated, "ThingUpdateTool");

        Assert.Contains(
            Compact("new global::WritePathFixture.ThingController(global::Microsoft.Extensions.DependencyInjection"
                + ".ServiceProviderServiceExtensions.GetRequiredService<global::WritePathFixture.ThingStore>(__sp))"),
            Compact(body),
            StringComparison.Ordinal);
        Assert.Contains("global::System.IServiceProvider __sp", body, StringComparison.Ordinal);
        Assert.Contains(
            Compact("GeneratedTool(string __name, global::System.IServiceProvider __sp,"), Compact(generated),
            StringComparison.Ordinal);
        Assert.Contains(
            Compact("ThingUpdateTool(__sp, __pat, __id, __uid, __a, __ct)"), Compact(generated), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a body shape is bound member by member from the same argument vocabulary a scalar is")]
    public void A_body_shape_is_bound_from_the_arguments_rather_than_deserialized()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains("new global::WritePathFixture.ThingPatch(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Deserialize", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a date argument keeps the host's own refusal wording instead of collapsing into the mask")]
    public void A_malformed_date_is_refused_in_its_own_words()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        var refusal = System.Text.RegularExpressions.Regex.Match(
            body,
            @"if \(!global::Neemle\.ApiLite\.McpArgs\.TryDate\(__a, ""startDate"", out var (__k\d+), out var (__g\d+)\)\)\s*\{\s*"
            + @"return global::Neemle\.ApiLite\.McpWire\.ToolError\(__id, \2\);");

        Assert.True(refusal.Success,
            $"the date binder must hand back TryDate's own wording, not the mask:\n{body}");
        Assert.Contains(refusal.Groups[1].Value, body[(refusal.Index + refusal.Length)..], StringComparison.Ordinal);
        Assert.DoesNotContain("TryDate(__a, \"startDate\", out var", body[(refusal.Index + refusal.Length)..], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an argument the catalogue declares with a DIFFERENT JSON type fails the build BY NAME")]
    public void A_catalogue_type_disagreement_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(position: """OptSet("position")""")), "APILITE009");

        Assert.Contains("position", reported.GetMessage());
        Assert.Contains("integer", reported.GetMessage());
        Assert.Contains("array", reported.GetMessage());
    }

    [Fact(DisplayName = "an OPTIONAL catalogue argument the wrapper binds nothing from fails the build BY NAME")]
    public void A_declared_but_unbound_argument_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(extra: """, Opt("nickname")""")), "APILITE009");

        Assert.Contains("nickname", reported.GetMessage());
        Assert.Contains("silently dropped", reported.GetMessage());
    }

    [Fact(DisplayName = "two [McpTool] declarations of one tool name fail the build BY NAME rather than picking one")]
    public void A_tool_declared_twice_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(twin: true)), "APILITE010");

        Assert.Contains("thing.update", reported.GetMessage());
        Assert.Contains("Twin", reported.GetMessage());
    }

    [Fact(DisplayName = "a binder whose runtime helper does not exist fails the build naming the helper")]
    public void A_missing_runtime_helper_is_refused_by_name()
    {
        var source = Fixture().Replace(
            "public static bool TryStrSet(",
            "public static bool NotTheHelperTheBinderNames(",
            StringComparison.Ordinal);

        var reported = Only(Diagnostics(source), "APILITE007");

        Assert.Contains("TryStrSet", reported.GetMessage());
        Assert.Contains("Neemle.ApiLite.McpArgs", reported.GetMessage());
    }

    [Fact(DisplayName = "a host helper of the same name does NOT stand in for the runtime one the wrapper calls")]
    public void A_host_helper_does_not_satisfy_the_runtime_binder()
    {
        var source = Fixture()
            .Replace(
                "public static bool TryStrSet(object a, string name, out System.Collections.Generic.List<string>? value, out string error) { value = null; error = \"\"; return true; }",
                "",
                StringComparison.Ordinal)
            .Replace(
                "public void Stamp(Guid tenantId, Guid scopeId) { }",
                "public void Stamp(Guid tenantId, Guid scopeId) { }\n\n"
                + "                public static bool TryStrSet(object a, string name, out System.Collections.Generic.List<string>? value, out string error) { value = null; error = \"\"; return true; }",
                StringComparison.Ordinal);

        var reported = Only(Diagnostics(source), "APILITE007");

        Assert.Contains("TryStrSet", reported.GetMessage());
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated.Substring(start) : generated[start..end];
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
        GeneratorCompileHarness.Compile("WritePathFixture", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private const string Twin = """

            public sealed class TwinController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson),
                    StampFrom = ".",
                    Audit = "thing updated",
                    Arguments = ["id = id"])]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update([CurrentUser] Guid userId, Guid id) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }
        """;

    private static string Fixture(string position = """OptInt("position")""", string extra = "", bool twin = false) =>
        FixtureTemplate
            .Replace("{POSITION}", position, StringComparison.Ordinal)
            .Replace("{EXTRA}", extra, StringComparison.Ordinal)
            .Replace("{TWIN}", twin ? Twin : "", StringComparison.Ordinal);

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
                public string Mask { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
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

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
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
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
                public static int? IntN(object a, string name) => null;
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
                public static bool TryStrSet(object a, string name, out System.Collections.Generic.List<string>? value, out string error) { value = null; error = ""; return true; }
                public static bool TryDate(object a, string name, out System.DateTime? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
            }
        }

        namespace WritePathFixture
        {
            public sealed class Pat { }

            public sealed class Thing
            {
                public Guid Id { get; set; }
                public Guid TenantId { get; set; }
                public Guid ScopeId { get; set; }
            }

            public sealed record ThingPatch(
                string? Title,
                int? Position,
                double? Weight,
                bool? Pinned,
                System.Collections.Generic.IReadOnlyList<string>? Labels,
                DateTime? StartDate);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingStore { }

            public sealed class ThingController(ThingStore store)
            {
                public ThingStore Store => store;

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson),
                    StampFrom = ".",
                    Audit = "thing updated",
                    Arguments = ["id = id"])]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update([CurrentUser] Guid userId, Guid id, ThingPatch patch) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }
        {TWIN}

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

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);
                private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);
                private static Arg OptInt(string n, string? hint = null) => new(n, "integer", false, hint);
                private static Arg OptNum(string n, string? hint = null) => new(n, "number", false, hint);
                private static Arg OptBool(string n, string? hint = null) => new(n, "boolean", false, hint);
                private static Arg OptSet(string n, string? hint = null) => new(n, "array", false, hint, AcceptsBareString: true);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("thing.update", "update one thing",
                        [Req("id", "thing UUID"), Opt("title"), {POSITION}, OptNum("weight"), OptBool("pinned"),
                         OptSet("labels"), Opt("startDate", "yyyy-MM-dd"){EXTRA}]),
                };
            }
        }
        """;
}
