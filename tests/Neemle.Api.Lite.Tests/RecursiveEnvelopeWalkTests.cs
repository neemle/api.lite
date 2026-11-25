using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Neemle.Api.Lite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class RecursiveEnvelopeWalkTests
{
    private const string Tool = "thing.read";

    [Fact(DisplayName = "the recursion fixture is real C# and compiles before any verdict is read off it")]
    public void The_fixture_compiles()
    {
        var errors = Compile(Fixture()).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

        Assert.True(errors.Count == 0,
            "the fixture must COMPILE before a schema generated from it means anything: "
            + string.Join(" | ", errors.Select(d => d.Id + ":" + d.GetMessage())));
    }

    [Fact(DisplayName = "a collection whose element is itself a collection recurses instead of being refused")]
    public void A_collection_of_collections_recurses()
    {
        var rows = Property("rows");

        Assert.Equal("\"array\"", rows.GetProperty("type").GetRawText());
        var inner = rows.GetProperty("items");
        Assert.Equal("\"array\"", inner.GetProperty("type").GetRawText());
        Assert.Equal("\"string\"", inner.GetProperty("items").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "a dictionary whose value is a collection of records recurses through both hops")]
    public void A_dictionary_of_collections_of_records_recurses()
    {
        var grid = Property("grid");

        Assert.Equal("\"object\"", grid.GetProperty("type").GetRawText());
        var listed = grid.GetProperty("additionalProperties");
        Assert.Equal("\"array\"", listed.GetProperty("type").GetRawText());

        var cell = listed.GetProperty("items");
        Assert.Equal("\"object\"", cell.GetProperty("type").GetRawText());
        Assert.Equal(new[] { "label", "weight" }, Names(cell, "required"));
        Assert.Equal("\"number\"", cell.GetProperty("properties").GetProperty("weight").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "a collection whose element is a dictionary recurses the other way round too")]
    public void A_collection_of_dictionaries_recurses()
    {
        var buckets = Property("buckets");

        Assert.Equal("\"array\"", buckets.GetProperty("type").GetRawText());
        var bucket = buckets.GetProperty("items");
        Assert.Equal("\"object\"", bucket.GetProperty("type").GetRawText());
        Assert.Equal("\"integer\"", bucket.GetProperty("additionalProperties").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "the walk keeps applying, so three levels of nesting is not a special case")]
    public void Three_levels_of_nesting_is_not_a_special_case()
    {
        var cube = Property("cube");

        Assert.Equal("\"array\"", cube.GetProperty("type").GetRawText());
        Assert.Equal("\"array\"", cube.GetProperty("items").GetProperty("type").GetRawText());
        Assert.Equal("\"array\"", cube.GetProperty("items").GetProperty("items").GetProperty("type").GetRawText());
        Assert.Equal("\"integer\"",
            cube.GetProperty("items").GetProperty("items").GetProperty("items").GetProperty("type").GetRawText());
    }

    [Fact(DisplayName = "prose stays on the property that declares it, not on the element the walk descends to")]
    public void Prose_stays_on_the_declaring_property()
    {
        var rows = Property("rows");

        Assert.Equal("One row per line, each line already split into its cells.",
            rows.GetProperty("description").GetString());
        Assert.False(rows.GetProperty("items").TryGetProperty("description", out _),
            "the element inherited its property's prose, which would publish the same sentence at two depths");
    }

    [Fact(DisplayName = "the same nested record reached twice is INLINED twice, not shared through a $ref")]
    public void A_repeated_record_is_inlined_at_both_sites()
    {
        var schema = Schema(Emit(Fixture()));

        var fromDictionary = schema.GetProperty("properties").GetProperty("grid")
            .GetProperty("additionalProperties").GetProperty("items");
        var fromList = schema.GetProperty("properties").GetProperty("cells").GetProperty("items");

        Assert.Equal(fromDictionary.GetRawText(), fromList.GetRawText());
        Assert.DoesNotContain("$ref", schema.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("$defs", schema.GetRawText(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a record that reaches itself THROUGH a collection is refused by name, not walked forever")]
    public void A_cycle_through_a_collection_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(cycle: true)), "APILITE007");

        Assert.Contains("contains itself", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Fx.Node", reported.GetMessage(), StringComparison.Ordinal);
    }

    private static JsonElement Property(string name) =>
        Schema(Emit(Fixture())).GetProperty("properties").GetProperty(name);

    private static JsonElement Schema(string generated)
    {
        var marker = $"[\"{Tool}\"] = ";
        var start = generated.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated outputSchema for '{Tool}':\n{generated}");

        var open = start + marker.Length;
        Assert.Equal('"', generated[open]);
        var i = open + 1;
        while (i < generated.Length && generated[i] != '"')
        {
            if (generated[i] == '\\') i++;
            i++;
        }
        Assert.True(i < generated.Length, $"the emitted schema literal is never closed:\n{generated}");

        using var literal = JsonDocument.Parse(generated.Substring(open, i + 1 - open));
        using var schema = JsonDocument.Parse(literal.RootElement.GetString()!);
        return schema.RootElement.Clone();
    }

    private static string[] Names(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(x => x.GetString() ?? "").OrderBy(x => x, StringComparer.Ordinal)]
            : [];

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
        GeneratorCompileHarness.Compile("FxWalk", source, Framework);

    private static readonly MetadataReference[] Framework = GeneratorCompileHarness.FrameworkReferences();

    private static string Fixture(bool cycle = false) =>
        FixtureTemplate.Replace(
            "{CYCLE}",
            cycle ? "public required IReadOnlyList<Node> Tree { get; init; }" : "",
            StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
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

        namespace Neemle.Api.Lite
        {
            [AttributeUsage(AttributeTargets.Class, Inherited = false)]
            public sealed class McpEnvelopeAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Property, Inherited = false)]
            public sealed class McpSchemaProseAttribute : Attribute
            {
                public McpSchemaProseAttribute(string description) { Description = description; }
                public string Description { get; }
            }

            [AttributeUsage(AttributeTargets.Property, Inherited = false)]
            public sealed class McpSchemaFragmentAttribute : Attribute
            {
                public McpSchemaFragmentAttribute(string schema) { Schema = schema; }
                public string Schema { get; }
            }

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
                public static int? IntN(object a, string name) => null;
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
            }
        }

        namespace Fx
        {
            public sealed class Token
            {
                public Guid Id { get; set; }
            }

            public sealed record Cell
            {
                public required string Label { get; init; }

                public required double Weight { get; init; }
            }

            public sealed record Node
            {
                public required string Name { get; init; }

                public required IReadOnlyList<Node> Children { get; init; }
            }

            [McpEnvelope]
            public sealed record NestedEnvelope
            {
                public int SchemaVersion => 1;

                [McpSchemaProse("One row per line, each line already split into its cells.")]
                public required IReadOnlyList<IReadOnlyList<string>> Rows { get; init; }

                public required IReadOnlyDictionary<string, IReadOnlyList<Cell>> Grid { get; init; }

                public required IReadOnlyList<Cell> Cells { get; init; }

                public required IReadOnlyList<IReadOnlyDictionary<string, int>> Buckets { get; init; }

                public required IReadOnlyList<IReadOnlyList<IReadOnlyList<int>>> Cube { get; init; }

                {CYCLE}

                [JsonIgnore]
                public Guid WorkspaceId => Guid.Empty;

                [JsonIgnore]
                public Guid ProjectId => Guid.Empty;
            }

            public static class NestedEnvelopeView
            {
                public static string Render(NestedEnvelope envelope) => "";
            }

            [JsonSerializable(typeof(NestedEnvelope))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.read",
                    Description = "read one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(NestedEnvelopeView),
                    Serialized = typeof(ThingJson),
                    Arguments = ["id = id"])]
                public Task<Neemle.Api.Lite.Outcome<NestedEnvelope>> Read([CurrentUser] Guid userId, Guid id) =>
                    Task.FromResult(new Neemle.Api.Lite.Outcome<NestedEnvelope>());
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
