using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpAliasedIdRequirednessTests
{
    [Fact(DisplayName = "a NON-NULLABLE Guid read from two spellings publishes BOTH of them REQUIRED when no group "
                        + "is declared over them — required-ness is derived from the type and every spelling "
                        + "inherits it")]
    public void Both_alias_spellings_inherit_the_parameters_derived_required_flag()
    {
        var entry = Catalogue(Emit(Fixture("Guid id")));

        Assert.Contains(
            "new(\"id\", \"string\", true, null, false, new string[] { \"thingId\" })", entry, StringComparison.Ordinal);
        Assert.Contains(
            "new(\"thingId\", \"string\", true, null, false, new string[] { \"id\" })", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the SAME parameter as Guid? publishes NEITHER spelling required — the nullability of the "
                        + "parameter is the only thing that decides it")]
    public void A_nullable_parameter_is_what_publishes_an_aliased_id_optional()
    {
        var entry = Catalogue(Emit(Fixture("Guid? id")));

        Assert.Contains(
            "new(\"id\", \"string\", false, null, false, new string[] { \"thingId\" })", entry, StringComparison.Ordinal);
        Assert.Contains(
            "new(\"thingId\", \"string\", false, null, false, new string[] { \"id\" })", entry, StringComparison.Ordinal);
    }

    private static string Catalogue(string generated)
    {
        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated catalogue was emitted at all:\n{generated}");
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static string Emit(string source)
    {
        var run = GeneratorCompileHarness.Run(Compile(source), new McpToolGenerator());

        var errors = run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0,
            "the fixture was refused: " + string.Join(" | ", errors.Select(d => d.Id + ":" + d.GetMessage())));

        return run.Text("ApiLite.McpTools.g.cs");
    }

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("AliasedId", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(string id) => Skeleton.Replace("{ID}", id, StringComparison.Ordinal);

    private const string Skeleton = """
        using System;
        using System.Collections.Generic;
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
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
                public string[] AliasHints { get; set; } = new string[0];
                public string[] Required { get; set; } = new string[0];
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
                public static Guid? GidN(object a, string name) => null;
            }
        }

        namespace AliasedIdFixture
        {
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
                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.read",
                    Description = "read one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson),
                    Arguments = ["id = id | thingId"])]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read([CurrentUser] Guid userId, {ID}) =>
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
