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

[Trait("Layer", "Unit")]
public class McpMapShapedArgumentTests
{
    [Fact(DisplayName = "every declarable type both ACCEPTS some JSON kind and REFUSES some, so a type that admits everything is not declarable")]
    public void The_declarable_vocabulary_and_the_kind_rule_agree()
    {
        Assert.Contains(McpArgumentValidation.TypeObject, McpArgumentValidation.DeclarableTypes);

        foreach (var type in McpArgumentValidation.DeclarableTypes)
        {
            var answers = McpArgumentValidation.WireKinds.ToDictionary(k => k, k => Kind(type, k));

            Assert.True(answers.Values.Any(e => e is null),
                $"'{type}' is named as declarable and no JSON kind satisfies it, so every call carrying it "
                + "is refused and the refusal advertises a type nothing can be sent under");

            var refused = answers.Where(x => x.Value is not null).ToList();
            Assert.True(refused.Count > 0,
                $"'{type}' is named as declarable and accepts EVERY JSON kind, which is the fall-through "
                + "this leaf closed, reachable again through the vocabulary instead of through the rule");

            foreach (var (kind, error) in refused)
                Assert.True(error!.StartsWith("Wrong type for argument", StringComparison.Ordinal),
                    $"'{type}' refuses {kind}, but not as a wrong TYPE — it reads '{error}'. A type the rule "
                    + "does not know refuses every kind as UNVALIDATABLE, and counting that here would let an "
                    + "armless vocabulary entry satisfy the refusal half");
        }
    }

    [Fact(DisplayName = "an argument declared `object` accepts an object and refuses a string, a number and an array")]
    public void A_map_shaped_argument_admits_an_object_and_nothing_else()
    {
        Assert.Null(Kind(McpArgumentValidation.TypeObject, McpArgumentValidation.KindObject));

        foreach (var kind in new[]
        {
            McpArgumentValidation.KindString, McpArgumentValidation.KindNumber,
            McpArgumentValidation.KindBoolean, McpArgumentValidation.KindArray,
        })
        {
            var error = Kind(McpArgumentValidation.TypeObject, kind);

            Assert.NotNull(error);
            Assert.Contains("Wrong type for argument of tool 'some.tool'", error);
            Assert.Contains("'fields' expects an object whose values are scalars", error);
            Assert.Contains($"got {McpArgumentValidation.Article(kind)} {kind}", error);
        }
    }

    [Fact(DisplayName = "a JSON null is still ABSENT rather than a wrongly-typed map, exactly as it is for every other type")]
    public void A_null_map_is_left_to_the_required_check()
    {
        Assert.Null(Kind(McpArgumentValidation.TypeObject, McpArgumentValidation.KindNull));
    }

    [Fact(DisplayName = "an argument whose declared type has no rule is refused for every kind a VALUE can carry, and the refusal names the type, not the caller's value")]
    public void An_unvalidatable_declared_type_is_refused_rather_than_waved_through()
    {
        foreach (var kind in McpArgumentValidation.WireKinds)
        {
            var error = Kind("some-future-type", kind);

            Assert.NotNull(error);
            Assert.Contains("Unvalidatable argument for tool 'some.tool'", error);
            Assert.Contains("'fields' is declared 'some-future-type'", error);
            Assert.Contains("Nothing was written.", error);
            Assert.DoesNotContain("Wrong type for argument", error);
        }

        Assert.False(McpArgumentValidation.IsRecognizedDeclaredType("some-future-type"));
    }

    [Fact(DisplayName = "JSON null is the ONE kind that never reaches the unvalidatable check, because absence is read before any type is — and the refusal says so")]
    public void A_null_value_never_reaches_the_unvalidatable_check()
    {
        Assert.Null(Kind("some-future-type", McpArgumentValidation.KindNull));
        Assert.DoesNotContain(McpArgumentValidation.KindNull, McpArgumentValidation.WireKinds);

        var refusal = Kind("some-future-type", McpArgumentValidation.KindString);

        Assert.NotNull(refusal);
        Assert.Contains(
            "every value sent under that name is refused here alike, whatever its JSON type — with ONE "
            + "exception, JSON null, which is read as ABSENT before any type is looked at and so never "
            + "reaches this check at all.",
            refusal);
    }

    private static string? Kind(string declaredType, string suppliedKind) =>
        McpArgumentValidation.ValidateKinds(
            "some.tool",
            new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
            {
                ["fields"] = new(declaredType),
            },
            [new KeyValuePair<string, string>("fields", suppliedKind)]);

    [Fact(DisplayName = "a map whose values are scalars or null passes, and the same map with a nested object does not")]
    public void The_map_value_check_admits_scalars_and_refuses_structure()
    {
        Assert.Null(Map("""{"fields":{"a":"text","b":3,"c":true,"d":null}}"""));

        var nested = Map("""{"fields":{"a":"text","b":{"deep":1}}}""");
        Assert.NotNull(nested);
        Assert.Contains("'fields.b' is an object", nested);
        Assert.DoesNotContain("'fields.a'", nested);
        Assert.Contains("Tool 'some.tool'", nested);
        Assert.Contains("nothing was written", nested);
    }

    [Fact(DisplayName = "an array value is refused by the same clause and named by its own key")]
    public void The_map_value_check_refuses_an_array()
    {
        var error = Map("""{"fields":{"labels":["one","two"]}}""");

        Assert.NotNull(error);
        Assert.Contains("'fields.labels' is an array", error);
    }

    [Fact(DisplayName = "a map contract declared without the opt-in opts OUT of arrays, so the "
                        + "pre-dispatch check refuses a flat string array in the sentence it always used")]
    public void A_declared_map_opts_out_of_arrays_by_default()
    {
        Assert.False(new McpArgumentValidation.McpArgumentContract(McpArgumentValidation.TypeObject)
            .AllowsStringArrayValues);

        Assert.Equal(
            "Tool 'some.tool': " + McpArgumentValidation.MapValueRefusal(["'fields.labels' is an array"]),
            Map("""{"fields":{"labels":["one","two"]}}"""));
    }

    [Fact(DisplayName = "the scalar binder refuses a flat string array in the SAME sentence the pre-dispatch "
                        + "check produces, so widening either door alone shows up here")]
    public void The_scalar_binder_and_the_gate_agree_about_a_flat_string_array()
    {
        const string json = """{"fields":{"labels":["one","two"]}}""";

        using var doc = JsonDocument.Parse(json);
        Assert.False(McpArgs.TryScalarMap(doc.RootElement, "fields", out var read, out var error));
        Assert.Null(read);
        Assert.Equal(McpArgumentValidation.MapValueRefusal(["'fields.labels' is an array"]), error);
        Assert.Equal("Tool 'some.tool': " + error, Map(json));
    }

    [Fact(DisplayName = "every offending key is named, not just the first")]
    public void The_map_value_check_names_all_of_them()
    {
        var error = Map("""{"fields":{"a":{"x":1},"b":[1],"c":"fine"}}""");

        Assert.NotNull(error);
        Assert.Contains("'fields.a' is an object", error);
        Assert.Contains("'fields.b' is an array", error);
        Assert.DoesNotContain("'fields.c'", error);
    }

    [Fact(DisplayName = "the map value check reads only arguments DECLARED as maps, so a JSON object elsewhere is not its business")]
    public void The_map_value_check_ignores_arguments_that_are_not_declared_maps()
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["q"] = new(McpArgumentValidation.TypeString),
        };

        using var doc = JsonDocument.Parse("""{"q":{"nested":{"deep":1}}}""");

        Assert.Null(McpArgumentValidation.ValidateMapArguments("some.tool", declared, doc.RootElement));
    }

    private static string? Map(string argumentsJson)
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["fields"] = new(McpArgumentValidation.TypeObject),
        };

        using var doc = JsonDocument.Parse(argumentsJson);
        return McpArgumentValidation.ValidateMapArguments("some.tool", declared, doc.RootElement);
    }

    [Fact(DisplayName = "the binder reads a scalar map, and an absent or null argument binds to no map at all")]
    public void The_binder_reads_scalars_and_treats_absence_as_unset()
    {
        using var supplied = JsonDocument.Parse("""{"fields":{"a":"text","b":3,"c":true,"d":false,"e":null}}""");
        Assert.True(McpArgs.TryScalarMap(supplied.RootElement, "fields", out var read, out var error));
        Assert.Equal("", error);
        Assert.NotNull(read);
        Assert.Equal("text", read!["a"]);
        Assert.Equal(3d, read["b"]);
        Assert.Equal(true, read["c"]);
        Assert.Equal(false, read["d"]);
        Assert.Null(read["e"]);

        foreach (var json in new[] { """{"other":1}""", """{"fields":null}""" })
        {
            using var absent = JsonDocument.Parse(json);
            Assert.True(McpArgs.TryScalarMap(absent.RootElement, "fields", out var none, out var quiet));
            Assert.Null(none);
            Assert.Equal("", quiet);
        }
    }

    [Fact(DisplayName = "the binder refuses a non-scalar value in the SAME sentence the pre-dispatch check produces")]
    public void The_binder_and_the_pre_dispatch_check_share_one_sentence()
    {
        using var doc = JsonDocument.Parse("""{"fields":{"b":{"deep":1}}}""");

        Assert.False(McpArgs.TryScalarMap(doc.RootElement, "fields", out var read, out var error));
        Assert.Null(read);
        Assert.Equal(McpArgumentValidation.MapValueRefusal(["'fields.b' is an object"]), error);
    }

    [Fact(DisplayName = "the binder refuses a value that is not an object at all, naming what arrived")]
    public void The_binder_refuses_a_non_object()
    {
        using var doc = JsonDocument.Parse("""{"fields":["one"]}""");

        Assert.False(McpArgs.TryScalarMap(doc.RootElement, "fields", out _, out var error));
        Assert.Contains("must be an object whose values are scalars; got an array", error);
    }

    [Fact(DisplayName = "a marked map member is published as ONE argument of type object, carrying the node the envelope schema publishes")]
    public void A_marked_container_is_declared_and_published_from_the_one_point()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains(Compact("new(\"fields\", \"object\", false"), Compact(entry), StringComparison.Ordinal);
        Assert.Contains("Schema: \"", entry, StringComparison.Ordinal);
        Assert.Contains(
            "\\\"additionalProperties\\\":{\\\"type\\\":[\\\"string\\\",\\\"number\\\",\\\"boolean\\\",\\\"null\\\"]}",
            entry, StringComparison.Ordinal);
        Assert.Contains(McpEnvelopeSchema.Json(MapProse.Default).Trim('"'), entry, StringComparison.Ordinal);
        Assert.Contains("new(\"title\", \"string\", false", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marked container binds through the map helper and hands back that helper's own refusal")]
    public void A_marked_container_binds_through_the_map_helper()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains(
            "global::Neemle.ApiLite.McpArgs.TryScalarMap(__a, \"fields\", out var", body, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpWire.ToolError(__id, __g", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an UNMARKED map member is still not a declarable argument, so the marker is what declares it and not the type")]
    public void The_type_alone_does_not_make_a_member_declarable()
    {
        var reported = Only(Diagnostics(Fixture(marker: "")), "APILITE007");

        Assert.Contains("'Fields'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("has no binder", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marker on a member that is not a string-keyed map is refused by the same reader all three walks use")]
    public void A_marked_member_that_is_not_a_map_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(container: "string? Fields")), "APILITE007");

        Assert.Contains("[McpConfiguredMap]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("not a string-keyed map", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the marker over a map of non-scalar values is refused, because the published node says scalars")]
    public void A_marked_map_of_non_scalar_values_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(container:
                "System.Collections.Generic.IReadOnlyDictionary<string, MapShapedFixture.Thing>? Fields")),
            "APILITE007");

        Assert.Contains("[McpConfiguredMap]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("MapShapedFixture.Thing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a marked container that is not nullable is refused, because an absent map binds to null")]
    public void A_non_nullable_marked_container_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(container:
                "System.Collections.Generic.IReadOnlyDictionary<string, object?> Fields")),
            "APILITE007");

        Assert.Contains("not nullable", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Declare the member nullable", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a marked container that also carries [ApiParam] is refused, because one node cannot carry two descriptions")]
    public void A_marked_container_with_its_own_prose_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(prose: "[property: ApiParam(Description = \"the configured fields\")]")),
            "APILITE007");

        Assert.Contains("[ApiParam]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("two sentences for one node", reported.GetMessage(), StringComparison.Ordinal);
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
        GeneratorCompileHarness.Compile("MapShaped", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(
        string container = "System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields",
        string marker = "[property: McpConfiguredMap]",
        string prose = "") =>
        FixtureTemplate
            .Replace("{CONTAINER}", container, StringComparison.Ordinal)
            .Replace("{MARKER}", marker, StringComparison.Ordinal)
            .Replace("{PROSE}", prose, StringComparison.Ordinal);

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
            }

            [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
            public sealed class ApiParamAttribute : Attribute
            {
                public string Description { get; set; } = "";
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

            [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
            public sealed class McpConfiguredMapAttribute : Attribute { }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null,
                bool GroupRequired = false, string? Schema = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
                public static int? IntN(object a, string name) => null;
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
                public static bool TryScalarMap(
                    object a, string name,
                    out System.Collections.Generic.IReadOnlyDictionary<string, object?>? value, out string error)
                { value = null; error = ""; return true; }
            }
        }

        namespace MapShapedFixture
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

            public sealed record ThingUpdate(string? Title, {PROSE}{MARKER} {CONTAINER});

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update(
                    [CurrentUser] Guid userId, Guid id, ThingUpdate body) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }
            }
        }
        """;
}
