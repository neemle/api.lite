using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public sealed class ConfiguredArraySchemaTests
{
    private const string Container = "fields";


    [Fact(DisplayName = "an opted-in container over an object-valued map publishes the scalar-or-array union, not the plain scalar one")]
    public void An_opted_in_container_over_object_values_widens_the_mcp_schema()
    {
        var node = McpNode(Envelope(
            """[McpConfiguredMap(AllowsStringArrayValues = true)] public IReadOnlyDictionary<string, object?> Fields { get; init; }"""));

        Assert.Equal(
            """["string","number","boolean","null","array"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
        Assert.Equal(
            "\"string\"",
            node.GetProperty("additionalProperties").GetProperty("items").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "an opted-in container over a flat string-array-valued map is declarable")]
    public void An_opted_in_container_over_a_flat_string_array_map_is_declarable()
    {
        var node = McpNode(Envelope(
            """[McpConfiguredMap(AllowsStringArrayValues = true)] public IReadOnlyDictionary<string, IReadOnlyList<string>>? Fields { get; init; }"""));

        Assert.Equal(
            """["string","number","boolean","null","array"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "the same flat string-array-valued map WITHOUT the opt-in is refused exactly as an unmarked array-valued map always was")]
    public void An_unopted_array_valued_map_stays_refused()
    {
        var error = McpError(Envelope(
            """[McpConfiguredMap] public IReadOnlyDictionary<string, IReadOnlyList<string>>? Fields { get; init; }"""));

        Assert.Contains("scalar", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the opt-in admits a flat array of strings and nothing wider — an array of integers stays refused")]
    public void The_opt_in_does_not_admit_non_string_arrays()
    {
        var error = McpError(Envelope(
            """[McpConfiguredMap(AllowsStringArrayValues = true)] public IReadOnlyDictionary<string, IReadOnlyList<int>>? Fields { get; init; }"""));

        Assert.Contains("scalar", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the opt-in admits a flat array of strings and nothing wider — a map of records stays refused")]
    public void The_opt_in_does_not_admit_a_map_of_records()
    {
        var error = McpError(Envelope(
            """[McpConfiguredMap(AllowsStringArrayValues = true)] public IReadOnlyDictionary<string, Nested>? Fields { get; init; }""",
            "public sealed record Nested(string Only);"));

        Assert.Contains("scalar", error, StringComparison.Ordinal);
        Assert.Contains("Nested", error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a container marked with no explicit opt-in still publishes the untouched scalar-only union, unwidened")]
    public void The_default_marker_is_unchanged()
    {
        var node = McpNode(Envelope(
            """[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; }"""));

        Assert.Equal(
            """["string","number","boolean","null"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
        Assert.False(node.GetProperty("additionalProperties").TryGetProperty("items", out _));
    }


    [Fact(DisplayName = "the OpenAPI fragment ALSO derives the widened union for an opted-in container, from the same reader the MCP walk uses")]
    public void The_openapi_fragment_also_widens_for_an_opted_in_container()
    {
        var node = OpenApiNode(Body(
            """[Neemle.ApiLite.McpConfiguredMap(AllowsStringArrayValues = true)] public System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>? Fields { get; set; }"""));

        Assert.Equal(
            """["string","number","boolean","null","array"]""",
            node.GetProperty("additionalProperties").GetProperty("type").GetRawText());
        Assert.Equal(
            "\"string\"",
            node.GetProperty("additionalProperties").GetProperty("items").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "the OpenAPI walk still refuses an unopted array-valued map as APILITE017, naming it a scalar mismatch")]
    public void The_openapi_walk_still_refuses_an_unopted_array_valued_map()
    {
        var diagnostics = OpenApiDiagnostics(Body(
            "[Neemle.ApiLite.McpConfiguredMap] public System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>? Fields { get; set; }"));

        var only = Assert.Single(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList());
        Assert.Equal("APILITE017", only.Id);
        Assert.Contains("scalar", only.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the marker declares AllowsStringArrayValues as a public settable bool, and stays a property-only, non-multiple attribute")]
    public void The_marker_declares_the_opt_in_as_a_public_bool()
    {
        var property = typeof(McpConfiguredMapAttribute).GetProperty("AllowsStringArrayValues");

        Assert.NotNull(property);
        Assert.Equal(typeof(bool), property!.PropertyType);
        Assert.True(property.CanRead);
        Assert.True(property.CanWrite);

        var usage = typeof(McpConfiguredMapAttribute)
            .GetCustomAttributes(typeof(AttributeUsageAttribute), false)
            .Cast<AttributeUsageAttribute>()
            .Single();
        Assert.Equal(AttributeTargets.Property, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }

    [Fact(DisplayName = "the opt-in defaults to false, so a bare [McpConfiguredMap] is unaffected by it")]
    public void The_opt_in_defaults_to_false()
    {
        var marker = new McpConfiguredMapAttribute();

        Assert.False(marker.AllowsStringArrayValues);
    }


    [Fact(DisplayName = "the MCP argument (inputSchema) walk ALSO derives the widened union for an opted-in container, from the same one-point reader")]
    public void The_argument_walk_also_widens_for_an_opted_in_container()
    {
        var entry = Catalogue(Emit(ArgumentFixture(
            "[property: McpConfiguredMap(AllowsStringArrayValues = true)] "
            + "System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>? Fields")));

        Assert.Contains(Compact("new(\"fields\", \"object\", false"), Compact(entry), StringComparison.Ordinal);
        Assert.Contains(
            Compact(ConfiguredMapContainer.ScalarOrArrayValues.Replace("\"", "\\\"", StringComparison.Ordinal)),
            Compact(entry), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the argument walk still refuses an unopted array-valued map as APILITE007, naming it a scalar mismatch")]
    public void The_argument_walk_still_refuses_an_unopted_array_valued_map()
    {
        var reported = Only(
            Diagnostics(ArgumentFixture(
                "[property: McpConfiguredMap] "
                + "System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>? Fields")),
            "APILITE007");

        Assert.Contains("[McpConfiguredMap]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("scalar", reported.GetMessage(), StringComparison.Ordinal);
    }


    private const string ScalarUnion = """["string","number","boolean","null"]""";

    private const string ScalarOrArrayUnion = """["string","number","boolean","null","array"]""";

    private const string ScalarValuesClaim = "Values are scalars: string, number, boolean, or null for unset.";

    private const string ScalarOrArrayValuesClaim =
        "Values are scalars \u2014 string, number, boolean, or null for unset \u2014 or a flat array of strings "
        + "for a key whose configured type is a string array.";

    private const string OptedObjectMap =
        "[McpConfiguredMap(AllowsStringArrayValues = true)] "
        + "public IReadOnlyDictionary<string, object?> Fields { get; init; }";

    private const string BareObjectMap =
        "[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; }";

    private const string OptedOpenApiMap =
        "[Neemle.ApiLite.McpConfiguredMap(AllowsStringArrayValues = true)] "
        + "public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }";

    private const string BareOpenApiMap =
        "[Neemle.ApiLite.McpConfiguredMap] "
        + "public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }";

    private const string OptedArgumentMember =
        "[property: McpConfiguredMap(AllowsStringArrayValues = true)] "
        + "System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields";

    private const string BareArgumentMember =
        "[property: McpConfiguredMap] "
        + "System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields";

    [Fact(DisplayName = "the MCP outputSchema's description states the values its OWN additionalProperties "
                        + "union admits, so no client reads a union that admits an array beside a sentence "
                        + "that says the values are scalars")]
    public void The_mcp_output_node_states_the_values_its_union_admits()
    {
        AssertTheValuesClaimFollowsTheUnion(McpNode(Envelope(OptedObjectMap)).GetRawText(), escaped: false);
        AssertTheValuesClaimFollowsTheUnion(McpNode(Envelope(BareObjectMap)).GetRawText(), escaped: false);
    }

    [Fact(DisplayName = "the OpenAPI fragment's description states the values its OWN additionalProperties "
                        + "union admits \u2014 the second published channel, which takes its node from the same "
                        + "one-point reader and therefore published the same sentence")]
    public void The_openapi_fragment_states_the_values_its_union_admits()
    {
        AssertTheValuesClaimFollowsTheUnion(OpenApiNode(Body(OptedOpenApiMap)).GetRawText(), escaped: false);
        AssertTheValuesClaimFollowsTheUnion(OpenApiNode(Body(BareOpenApiMap)).GetRawText(), escaped: false);
    }

    [Fact(DisplayName = "the MCP inputSchema node the generated catalogue publishes states the values its OWN "
                        + "additionalProperties union admits, on the third surface")]
    public void The_argument_node_states_the_values_its_union_admits()
    {
        AssertTheValuesClaimFollowsTheUnion(Catalogue(Emit(ArgumentFixture(OptedArgumentMember))), escaped: true);
        AssertTheValuesClaimFollowsTheUnion(Catalogue(Emit(ArgumentFixture(BareArgumentMember))), escaped: true);
    }

    private static void AssertTheValuesClaimFollowsTheUnion(string published, bool escaped)
    {
        string Form(string json) => escaped ? json.Replace("\"", "\\\"", StringComparison.Ordinal) : json;

        var widened = published.Contains(Form(ScalarOrArrayUnion), StringComparison.Ordinal);
        var narrowed = published.Contains(Form(ScalarUnion), StringComparison.Ordinal);

        Assert.True(widened ^ narrowed,
            "this published container node carries neither of the two value unions this test holds, or both, "
            + "so nothing selects the sentence the agreement below is decided against: " + published);

        Assert.Contains(widened ? ScalarOrArrayValuesClaim : ScalarValuesClaim, published, StringComparison.Ordinal);
        Assert.DoesNotContain(
            widened ? ScalarValuesClaim : ScalarOrArrayValuesClaim, published, StringComparison.Ordinal);
    }

    private static JsonElement McpNode(string fixture) =>
        JsonDocument.Parse("{" + Built(fixture, out _) + "}").RootElement
            .GetProperty("properties").GetProperty(Container);

    private static string McpError(string fixture)
    {
        var schema = Built(fixture, out var error);
        Assert.Null(schema);
        Assert.NotEqual("", error);
        return error;
    }

    private static string? Built(string fixture, out string error)
    {
        var compilation = Compile(fixture);
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ":" + d.GetMessage()));

        var envelope = compilation.GetTypeByMetadataName("ConfiguredArrayProbe.ProbeEnvelope");
        Assert.NotNull(envelope);
        return McpEnvelopeSchema.Build(compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, envelope!, out error);
    }

    private static JsonElement OpenApiNode(string fixture) =>
        JsonDocument.Parse("{" + Constant(OpenApi(fixture), "Schemas") + "}").RootElement
            .GetProperty("Payload").GetProperty("properties").GetProperty(Container);

    private static string OpenApi(string fixture)
    {
        var (generated, diagnostics) = RunOpenApi(fixture);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
        Assert.False(string.IsNullOrWhiteSpace(generated), "the generator produced no ApiLite.OpenApi.g.cs");
        return generated;
    }

    private static Diagnostic[] OpenApiDiagnostics(string fixture) => RunOpenApi(fixture).Diagnostics;

    private static (string Generated, Diagnostic[] Diagnostics) RunOpenApi(string fixture)
    {
        var run = GeneratorCompileHarness.Run(Compile(fixture), new OpenApiGenerator());
        return (run.Text("ApiLite.OpenApi.g.cs"), [.. run.Diagnostics]);
    }

    private static string Constant(string generated, string name)
    {
        var marker = $"public const string {name} = \"";
        var start = generated.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the generated file declares no {name} constant: {generated}");
        start += marker.Length;
        var end = generated.IndexOf("\";", start, StringComparison.Ordinal);
        Assert.True(end > start || generated[start] == '"', $"the {name} constant is never closed: {generated}");
        return generated.Substring(start, end - start).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    private static string Envelope(string property, string extra = "") => $$"""
        using System.Collections.Generic;
        using Neemle.ApiLite;

        namespace ConfiguredArrayProbe;

        {{extra}}

        [McpEnvelope]
        public sealed class ProbeEnvelope
        {
            public string Key { get; init; } = "";

            {{property}}
        }
        """;

    private static string Body(string property, string extra = "") => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ConfiguredArrayProbe;

        [ApiController]
        public class ProbeController
        {
            [Post("things")]
            public System.Threading.Tasks.Task<IResult> Create(Payload body) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }

        public sealed class Payload
        {
            {{property}}
        }

        {{extra}}
        """;

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("ConfiguredArrayProbe", source, References);

    private static readonly MetadataReference[] References = GeneratorCompileHarness.LoadedAssemblyReferences();

    private static string ArgumentFixture(string member) =>
        ArgumentFixtureTemplate.Replace("{MEMBER}", member, StringComparison.Ordinal);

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
        GeneratorCompileHarness.Generate(CompileFrameworkOnly(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation CompileFrameworkOnly(string source) =>
        GeneratorCompileHarness.Compile("ConfiguredArrayArgument", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private const string ArgumentFixtureTemplate = """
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
            public sealed class McpConfiguredMapAttribute : Attribute
            {
                public bool AllowsStringArrayValues { get; set; }
            }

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
                public static bool TryConfiguredMap(
                    object a, string name, bool allowsStringArrayValues,
                    out System.Collections.Generic.IReadOnlyDictionary<string, object?>? value, out string error)
                { value = null; error = ""; return true; }
            }
        }

        namespace ConfiguredArrayArgument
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

            public sealed record ThingUpdate(string? Title, {MEMBER});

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
