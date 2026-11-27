using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpAccountScopeClassificationTests
{

    private const string AccountFree = "[McpAccountScope(McpAccountScopeClass.AccountFree, Reason = \"user-level tool\")]";

    internal const string Bound = "[McpAccountScope(McpAccountScopeClass.Bound, ProjectArg = \"projectId\")]";

    private const string Resolved =
        "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"id\")]";

    [Fact(DisplayName = "a tool with no [McpAccountScope] is refused by name, never defaulted")]
    public void An_unclassified_tool_is_a_build_error_naming_the_tool()
    {
        var run = Run(Fixture(scope: null));

        var reported = Only(run.Diagnostics, "APILITE022");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved kind ProjectOf does not cover is refused, not treated as AccountFree")]
    public void A_resolved_kind_outside_the_covered_set_is_a_build_error()
    {
        var run = Run(Fixture(
            "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = \"note\", IdArg = \"id\")]"));

        var reported = Only(run.Diagnostics, "APILITE023");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'note'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "only a compile-time constant on ProjectOfKinds counts as a covered kind")]
    public void A_non_constant_field_is_not_a_covered_kind()
    {
        var run = Run(Fixture(
            "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = \"sprint\", IdArg = \"id\")]"));

        Assert.Contains("'sprint'", Only(run.Diagnostics, "APILITE023").GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved IdArg that names no declared argument is refused, not skipped")]
    public void A_resolved_id_argument_the_tool_does_not_declare_is_a_build_error()
    {
        var run = Run(Fixture(
            "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"missing\")]"));

        var reported = Only(run.Diagnostics, "APILITE024");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'missing'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved tool that also takes a projectId is still held to its IdArg, so no name makes it Bound")]
    public void A_resolved_tool_with_a_project_id_parameter_stays_resolved()
    {
        var run = Run(Fixture(
            "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"missing\")]",
            "Guid id, string projectId"));

        Assert.Equal("APILITE024", Only(run.Diagnostics, "APILITE024").Id);
    }

    [Theory(DisplayName = "an AccountFree with a blank Reason is refused")]
    [InlineData("")]
    [InlineData("   ")]
    public void An_account_free_tool_with_no_reason_is_a_build_error(string reason)
    {
        var run = Run(Fixture($"[McpAccountScope(McpAccountScopeClass.AccountFree, Reason = \"{reason}\")]"));

        var reported = Only(run.Diagnostics, "APILITE025");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an AccountFree with no Reason member at all is refused")]
    public void An_account_free_tool_with_the_reason_omitted_is_a_build_error()
    {
        var run = Run(Fixture("[McpAccountScope(McpAccountScopeClass.AccountFree)]"));

        Assert.Equal("APILITE025", Only(run.Diagnostics, "APILITE025").Id);
    }

    [Theory(DisplayName = "a declaration carrying members its class does not take, or missing ones it needs, is refused")]
    [InlineData("McpAccountScopeClass.Resolved, IdArg = \"id\"", "Resolved needs both Kind and IdArg")]
    [InlineData("McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem", "Resolved needs both Kind and IdArg")]
    [InlineData("McpAccountScopeClass.Bound, Kind = ProjectOfKinds.WorkItem", "Bound carries no Kind or IdArg")]
    [InlineData("McpAccountScopeClass.Bound, IdArg = \"id\"", "Bound carries no Kind or IdArg")]
    [InlineData("McpAccountScopeClass.AccountFree, Reason = \"user-level\", IdArg = \"id\"", "AccountFree carries no Kind or IdArg")]
    [InlineData("McpAccountScopeClass.Bound, Reason = \"because\"", "Bound carries no Reason")]
    [InlineData("McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"id\", Reason = \"because\"", "Resolved carries no Reason")]
    public void A_declaration_with_the_wrong_members_is_a_build_error(string arguments, string expected)
    {
        var run = Run(Fixture($"[McpAccountScope({arguments})]"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a class outside Bound, Resolved and AccountFree is refused")]
    public void An_unknown_class_value_is_a_build_error()
    {
        var run = Run(Fixture("[McpAccountScope((McpAccountScopeClass)7)]"));

        Assert.Contains("is not Bound, Resolved or AccountFree", Only(run.Diagnostics, "APILITE026").GetMessage(),
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "each of the three classes, correctly declared, builds clean and emits the tool")]
    [InlineData(AccountFree, "Guid id")]
    [InlineData(Bound, "Guid id, string projectId")]
    [InlineData(Resolved, "Guid id")]
    public void A_correctly_classified_tool_is_emitted(string scope, string parameters)
    {
        var run = Run(Fixture(scope, parameters));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Bound declaration is honoured when its project binding is renamed")]
    public void A_bound_tool_whose_project_parameter_is_renamed_is_classified_bound()
    {
        var run = Run(Fixture(Bound.Replace("projectId", "ws", StringComparison.Ordinal), "Guid id, string ws"));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Bound declaration is honoured when its project binding is nested in a DTO")]
    public void A_bound_tool_whose_project_binding_is_nested_in_a_body_is_classified_bound()
    {
        var run = Run(Fixture(
            "[McpAccountScope(McpAccountScopeClass.Bound, ProjectArg = \"projectId\", AbsentReason = \"nothing is read without it\")]", "ThingBody body"));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a tool with a projectId argument and no declaration is still unclassified")]
    public void A_project_id_argument_does_not_classify_a_tool()
    {
        var run = Run(Fixture(scope: null, "Guid id, string projectId"));

        Assert.Equal("APILITE022", Only(run.Diagnostics, "APILITE022").Id);
    }

    [Fact(DisplayName = "the class is read, and each tool's emitted stage call names its own class")]
    public void Classification_reaches_the_generated_source_as_the_class_the_tool_declared()
    {
        foreach (var (scope, parameters, expected) in new[]
        {
            (AccountFree, "Guid id", "McpAccountScopeClass.AccountFree"),
            (Bound, "Guid id, string projectId", "McpAccountScopeClass.Bound"),
            (Resolved, "Guid id", "McpAccountScopeClass.Resolved"),
        })
        {
            var generated = Run(Fixture(scope, parameters)).Generated;

            Assert.Contains("ThingUpdateTool", generated, StringComparison.Ordinal);
            Assert.Contains(expected, generated, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the covered kinds the generator reads are exactly the ones ProjectOfKinds declares")]
    public void The_generator_reads_the_covered_kinds_from_the_bound_declaration()
    {
        var declared = GeneratorCompileHarness.Compile(
            "KindsDeclaration",
            "class Marker { }",
            [.. GeneratorCompileHarness.FrameworkReferences(),
                TestMetadataCache.FromFile(typeof(Neemle.ApiLite.ProjectOfKinds).Assembly.Location)]);

        var read = McpToolGenerator.CoveredKinds(declared, ApiLiteBindings.Default);

        var expected = typeof(Neemle.ApiLite.ProjectOfKinds)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(expected.Order(StringComparer.Ordinal), read.Order(StringComparer.Ordinal));
        Assert.NotEmpty(read);
    }

    [Fact(DisplayName = "a compilation that cannot see ProjectOfKinds covers no kind")]
    public void Without_the_declaration_no_resolved_kind_is_covered()
    {
        var bare = GeneratorCompileHarness.Compile("NoKindsDeclaration", "class Marker { }", FrameworkOnly);

        Assert.Empty(McpToolGenerator.CoveredKinds(bare, ApiLiteBindings.Default));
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

    internal static (Diagnostic[] Diagnostics, string Generated) Run(string source) =>
        Generated(GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ScopeFixture", source, FrameworkOnly),
            BuildProperties.WithActorAndUniqueCatch,
            new McpToolGenerator()));

    private static (Diagnostic[] Diagnostics, string Generated) Generated(GeneratorCompileHarness.Outcome run) =>
        ([.. run.Diagnostics], run.Text("ApiLite.McpTools.g.cs"));

    private static readonly MetadataReference[] FrameworkOnly =
        GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    internal static string Fixture(string? scope, string parameters = "Guid id") =>
        FixtureTemplate
            .Replace("{SCOPE}", scope ?? "", StringComparison.Ordinal)
            .Replace("{PARAMS}", parameters, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            public enum McpAccountScopeClass { Bound, Resolved, AccountFree }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class McpAccountScopeAttribute(McpAccountScopeClass scope) : Attribute
            {
                public McpAccountScopeClass Scope { get; } = scope;
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
                public string TenantArg { get; set; } = "";
                public string ProjectArg { get; set; } = "";
                public string AbsentReason { get; set; } = "";
            }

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

        namespace Neemle.ApiLite
        {
            public static class ProjectOfKinds
            {
                public const string WorkItem = "work_item";
                public const string SpecNode = "spec_node";
                public static readonly string NotAConstant = "sprint";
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
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
            }
        }

        namespace ScopeFixture
        {
            public sealed record ThingBody(string? Name, string? ProjectId);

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
                {SCOPE}
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update([CurrentUser] Guid userId, {PARAMS}) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    object token, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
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
