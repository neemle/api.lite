using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpUnreachableMalformedLiteralTests
{
    [Fact(DisplayName = "the one kind that IS admitted always binds: McpArgs.Str hands back the caller's own "
                        + "text for every JSON string, including the empty one")]
    public void A_json_string_always_binds()
    {
        foreach (var sent in new[] { "", " ", "\t", "ordinary", "  padded  " })
        {
            using var document = JsonDocument.Parse("{\"argument\":" + JsonSerializer.Serialize(sent) + "}");

            var bound = McpArgs.Str(document.RootElement, "argument");

            Assert.NotNull(bound);
            Assert.Equal(sent, bound, StringComparer.Ordinal);
        }
    }

    [Fact(DisplayName = "a Malformed literal on a required STRING argument fails the build, naming the argument "
                        + "and the binder that cannot fail")]
    public void A_literal_on_a_required_string_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(malformed: """, Malformed = ["title = title was unreadable"]""")));

        Assert.Contains("'title'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("McpArgs.Str", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("ValidateKinds", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("ValidateRequired", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("cannot be taken", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Malformed literal on a required BOOLEAN argument fails the build for the same reason")]
    public void A_literal_on_a_required_boolean_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(malformed: """, Malformed = ["flag = flag was unreadable"]""")));

        Assert.Contains("'flag'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("McpArgs.BoolN", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'boolean'", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal names the binders that CAN still fail, so an author is told where a literal "
                        + "is still the right declaration")]
    public void The_refusal_names_the_binders_that_still_fail()
    {
        var message = Only(Diagnostics(Fixture(malformed: """, Malformed = ["title = unreadable"]"""))).GetMessage();

        foreach (var live in new[] { "McpArgs.GidN", "McpArgs.IntN", "McpArgs.DblN" })
            Assert.Contains(live, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Malformed literal on a required GUID argument still compiles and still reaches the "
                        + "wrapper — the refusal is keyed on the binder, not on the declaration")]
    public void A_literal_on_a_required_guid_is_untouched()
    {
        var body = Wrapper(Emit(Fixture(malformed: """, Malformed = ["id = id must be a UUID"]""")), "ThingReadTool");

        Assert.Contains(
            Compact("return global::Neemle.ApiLite.McpWire.ToolError(__id, \"id must be a UUID\""), Compact(body),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a required string with NO literal still compiles, so the refusal fires on the "
                        + "declaration and not on the shape of the parameter")]
    public void A_required_string_without_a_literal_is_not_refused()
    {
        var body = Wrapper(Emit(Fixture()), "ThingReadTool");

        Assert.Contains("global::Neemle.ApiLite.McpArgs.Str(__a, \"title\")", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an echoing Mask over an unfailable required argument is told to drop the echo, and no "
                        + "longer to declare a literal the other refusal would then reject")]
    public void The_echoing_mask_refusal_stops_recommending_a_literal_that_cannot_be_declared()
    {
        var message = Only(Diagnostics(
            Fixture(parameters: "[CurrentUser] Guid userId, string title", mask: "Thing not found: {title}")))
            .GetMessage();

        Assert.Contains("Drop the echo from the Mask", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Declare a Malformed literal", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an echoing Mask over a required GUID still asks for the literal, because there the "
                        + "refusal really can be emitted")]
    public void The_echoing_mask_refusal_still_asks_for_a_literal_where_one_is_reachable()
    {
        var message = Only(Diagnostics(
            Fixture(parameters: "[CurrentUser] Guid userId, Guid id, string? note", mask: "Thing not found: {note}")))
            .GetMessage();

        Assert.Contains("Declare a Malformed literal", message, StringComparison.Ordinal);
    }


    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static Diagnostic Only(Diagnostic[] diagnostics)
    {
        var reported = diagnostics.Where(d => d.Id == "APILITE007").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE007, got {reported.Count}: "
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
        GeneratorCompileHarness.Compile("UnreachableFixture", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(
        string malformed = "",
        string mask = "Thing not found or access denied",
        string parameters = "[CurrentUser] Guid userId, Guid id, string title, bool flag") =>
        FixtureTemplate
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal)
            .Replace("{MASK}", mask, StringComparison.Ordinal)
            .Replace("{PARAMETERS}", parameters, StringComparison.Ordinal);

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
                public static bool? BoolN(object a, string name) => null;
                public static string Echo(string? value) => "";
            }
        }

        namespace UnreachableFixture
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
                [McpTool("thing.read",
                    Description = "read one thing",
                    Mask = "{MASK}",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson){MALFORMED})]
                public Task<Neemle.ApiLite.Outcome<Thing>> Read({PARAMETERS}) =>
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

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
