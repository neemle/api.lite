using System;
using System.IO;
using System.Linq;
using Neemle.Api.Lite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class GeneratorCapabilityTests
{
    private const string Args = "global::Neemle.Api.Lite.McpArgs";

    [Fact(DisplayName = "an action that asks for the calling PAT is handed the token the wrapper already holds")]
    public void A_current_pat_parameter_is_bound_from_the_wrappers_own_token()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains("global::Fx.Token __pat", body, StringComparison.Ordinal);
        Assert.Contains(".Update(__uid, __pat, ", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the calling PAT is not advertised as an MCP argument a caller could send")]
    public void The_pat_is_never_published_as_an_argument()
    {
        var generated = Emit(Fixture());
        var entry = Catalogue(generated);

        Assert.DoesNotContain("\"token\"", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("\"pat\"", entry, StringComparison.Ordinal);
        Assert.Contains("\"sprintId\"", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a [CurrentPat] parameter of a type the wrapper does not hold fails the build BY NAME")]
    public void A_current_pat_of_the_wrong_type_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(pat: "[CurrentPat] string token")), "APILITE007");

        Assert.Contains("token", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("string", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Fx.Token", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "one parameter cannot be both the calling user and the calling token")]
    public void A_parameter_marked_with_both_identities_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(pat: "[CurrentUser][CurrentPat] Token token")), "APILITE007");

        Assert.Contains("token", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("[CurrentUser]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("[CurrentPat]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable argument binds through the three-state helper and never through the collapsing one")]
    public void A_clearable_binds_through_its_own_helper()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains($"{Args}.TryClearableGuid(__a, \"sprintId\", out var", body, StringComparison.Ordinal);
        Assert.Contains($"{Args}.TryClearableInteger(__a, \"storyPoints\", out var", body, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Args}.GidN(__a, \"sprintId\")", body, StringComparison.Ordinal);
        Assert.DoesNotContain($"{Args}.IntN(__a, \"storyPoints\")", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable argument refuses an unreadable value in the helper's own wording, not the mask")]
    public void A_clearable_keeps_its_own_refusal()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        var refusal = System.Text.RegularExpressions.Regex.Match(
            body,
            @"if \(!global::Neemle.Api.Lite\.McpArgs\.TryClearableGuid\(__a, ""sprintId"", out var (__k\d+), out var (__g\d+)\)\) "
            + @"return global::Neemle.Api.Lite\.McpWire\.ToolError\(__id, \2\);");

        Assert.True(refusal.Success, $"the clearable binder must hand back its own wording, not the mask:\n{body}");
        Assert.Contains(refusal.Groups[1].Value, body[(refusal.Index + refusal.Length)..], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable argument is published OPTIONAL, because absence is one of its three answers")]
    public void A_clearable_is_published_optional()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains("new(\"sprintId\", \"string\", false, ", entry, StringComparison.Ordinal);
        Assert.Contains("new(\"storyPoints\", \"integer\", false, ", entry, StringComparison.Ordinal);
        Assert.Contains("new(\"id\", \"string\", true, ", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable of a type with no three-state reading fails the build BY NAME")]
    public void A_clearable_of_an_unreadable_type_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(points: "Clearable<double> weight")), "APILITE007");

        Assert.Contains("weight", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("double", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("UNCHANGED", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a NULLABLE clearable fails the build, because absence is already one of its states")]
    public void A_nullable_clearable_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(sprint: "Clearable<Guid>? sprintId")), "APILITE007");

        Assert.Contains("sprintId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("FOURTH", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable given two alias spellings is refused, because its refusal cannot be tried twice")]
    public void A_clearable_cannot_be_aliased_two_ways()
    {
        var reported = Only(
            Diagnostics(Fixture(aliases: """, "sprintId = sprintId | sprint" """)), "APILITE007");

        Assert.Contains("sprintId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("TryClearableGuid", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a clearable whose runtime helper does not exist fails the build naming the helper")]
    public void A_missing_clearable_helper_is_refused_by_name()
    {
        var source = Fixture().Replace(
            "public static bool TryClearableInteger(",
            "public static bool NotTheHelperTheBinderNames(",
            StringComparison.Ordinal);

        var reported = Only(Diagnostics(source), "APILITE007");

        Assert.Contains("TryClearableInteger", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Neemle.Api.Lite.McpArgs", reported.GetMessage(), StringComparison.Ordinal);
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
        GeneratorCompileHarness.Compile("FxCapability", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(
        string pat = "[CurrentPat] Token token",
        string sprint = "Clearable<Guid> sprintId",
        string points = "Clearable<int> storyPoints",
        string aliases = "") =>
        FixtureTemplate
            .Replace("{PAT}", pat, StringComparison.Ordinal)
            .Replace("{SPRINT}", sprint, StringComparison.Ordinal)
            .Replace("{POINTS}", points, StringComparison.Ordinal)
            .Replace("{ALIASES}", aliases, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Threading.Tasks;
        using Neemle.Api.Lite;

        namespace Neemle.Api.Lite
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
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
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

        namespace Neemle.Api.Lite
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
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
                public static bool TryClearableGuid(object a, string name, out Clearable<System.Guid> value, out string error) { value = default; error = ""; return true; }
                public static bool TryClearableInteger(object a, string name, out Clearable<int> value, out string error) { value = default; error = ""; return true; }
            }
        }

        namespace Fx
        {
            public sealed class Token
            {
                public Guid Id { get; set; }
                public string Name { get; set; } = "";
            }

            public sealed class Thing
            {
                public Guid Id { get; set; }
                public Guid WorkspaceId { get; set; }
                public Guid ProjectId { get; set; }
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson),
                    Arguments = ["id = id"{ALIASES}])]
                public Task<Neemle.Api.Lite.Outcome<Thing>> Update(
                    [CurrentUser] Guid userId, {PAT}, Guid id, {SPRINT}, {POINTS}) =>
                    Task.FromResult(new Neemle.Api.Lite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.Api.Lite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Token token, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid workspaceId, Guid projectId) { }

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
