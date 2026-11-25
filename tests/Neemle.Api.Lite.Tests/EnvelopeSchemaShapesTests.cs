using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Neemle.Api.Lite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class EnvelopeSchemaShapesTests
{
    private const string Tool = "thing.read";

    private const string HandWrittenSchema = """
    {
      "type": "object",
      "required": ["schemaVersion","type","bodies"],
      "properties": {
        "schemaVersion": { "type": "integer", "const": 1 },
        "type": { "type": "string", "const": "work_item" },
        "claim": { "type": ["object","null"],
          "description": "the AGENT LEASE on this item, or null when it has never been claimed. Present-and-null rather than absent, so 'unclaimed' and 'this server does not report claims' stay different observations. A lease is NOT a status and changes none.",
          "required": ["state","held","claimToken","holderLabel","holderUserId","claimedAt","expiresAt"],
          "properties": {
            "state": {"type":"string","description":"held | released | lapsed | revoked. `lapsed` means the holder stopped renewing — the item is free and was interrupted."},
            "held": {"type":"boolean","description":"state == held, as a boolean, so the common branch needs no string comparison."},
            "claimToken": {"type":"string","description":"The handle on this claim. KEEP IT: presenting it is the ONLY way to extend or release the lease."},
            "holderLabel": {"type":"string"}, "holderUserId": {"type":"string"},
            "holderAgentRunId": {"type":["string","null"]},
            "claimedAt": {"type":"string"}, "expiresAt": {"type":"string","description":"yyyy-MM-ddTHH:mm:ssZ."},
            "releasedAt": {"type":["string","null"],"description":"Non-null ⇒ the holder deliberately FINISHED. Null with a past expiresAt ⇒ it LAPSED — the holder died or stalled."},
            "previousHolderLabel": {"type":["string","null"],"description":"One generation of lineage: who held this item before the current holder took it over."},
            "previousLapsedAt": {"type":["string","null"]} } },
        "bodies": { "type": "object",
          "description": "One descriptor per long-text field — presence and true length, never the text. The text itself is in the prose content; pass field= to task.read for one body in full.",
          "additionalProperties": { "type": "object", "required": ["present","length","truncatedInText"], "properties": {
            "present": {"type":"boolean"}, "length": {"type":"integer"},
            "truncatedInText": {"type":"boolean","description":"true when the prose rendering shortened this body; the prose carries an explicit marker naming the same lengths."} } } },
        "provenance": { "type": ["object","string","null"],
          "description": "Server-stamped author/how/when for this entry. Downgraded to an inert JSON string if the stored blob is not well-formed JSON." },
        "cursor": { "type": ["string","null"] }
      }
    }
    """;

    private static readonly string[] ExpectedSchemaEnrichments =
    [
        "(root): required hand-written=[bodies,schemaVersion,type] "
        + "generated=[bodies,claim,provenance,schemaVersion,type]",
        "claim: required hand-written=[claimToken,claimedAt,expiresAt,held,holderLabel,holderUserId,state] "
        + "generated=[claimToken,claimedAt,expiresAt,held,holderAgentRunId,holderLabel,holderUserId,"
        + "previousHolderLabel,previousLapsedAt,releasedAt,state]",
    ];

    [Fact(DisplayName = "the fixture envelope is real C# and its schema is generated from that same compilation")]
    public void The_fixture_compiles_and_the_schema_comes_from_it()
    {
        var compilation = Compile(Fixture());
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

        Assert.True(errors.Count == 0,
            "the fixture envelope must COMPILE before a schema generated from it means anything: "
            + string.Join(" | ", errors.Select(d => d.Id + ":" + d.GetMessage())));

        Assert.Equal(JsonValueKind.Object, Schema(Emit(Fixture())).ValueKind);
    }

    [Fact(DisplayName = "a nullable nested record emits its own object body unioned with null")]
    public void A_nullable_nested_record_is_a_null_union_of_the_object()
    {
        var claim = Schema(Emit(Fixture())).GetProperty("properties").GetProperty("claim");

        Assert.Equal("""["object","null"]""", claim.GetProperty("type").GetRawText());
        Assert.Equal(JsonValueKind.Object, claim.GetProperty("properties").ValueKind);
        Assert.Contains("state", Names(claim, "required"));
    }

    [Fact(DisplayName = "a nullable nested record stays REQUIRED, because present-and-null is not absent")]
    public void A_nullable_nested_record_stays_required()
    {
        Assert.Contains("claim", Names(Schema(Emit(Fixture())), "required"));
    }

    [Fact(DisplayName = "[JsonIgnore(WhenWritingNull)] is the genuinely-absent case and stays OUT of required")]
    public void A_when_writing_null_property_is_optional_and_is_not_the_nullable_case()
    {
        var schema = Schema(Emit(Fixture()));

        Assert.DoesNotContain("cursor", Names(schema, "required"));
        Assert.Contains("cursor", Properties(schema));
        Assert.Equal("""["string","null"]""",
            schema.GetProperty("properties").GetProperty("cursor").GetProperty("type").GetRawText());
        Assert.Contains("claim", Names(schema, "required"));
    }

    [Fact(DisplayName = "a string-keyed dictionary emits additionalProperties over the value type's own schema")]
    public void A_dictionary_emits_additional_properties()
    {
        var bodies = Schema(Emit(Fixture())).GetProperty("properties").GetProperty("bodies");

        Assert.Equal("\"object\"", bodies.GetProperty("type").GetRawText());
        Assert.False(bodies.TryGetProperty("properties", out _));

        var value = bodies.GetProperty("additionalProperties");
        Assert.Equal("\"object\"", value.GetProperty("type").GetRawText());
        Assert.Equal(new[] { "length", "present", "truncatedInText" }, Properties(value));
        Assert.Equal(new[] { "length", "present", "truncatedInText" }, Names(value, "required"));
    }

    [Fact(DisplayName = "a declared fragment is emitted verbatim for a type the generator cannot derive")]
    public void A_declared_fragment_is_emitted_verbatim()
    {
        var provenance = Schema(Emit(Fixture())).GetProperty("properties").GetProperty("provenance");

        Assert.Equal("""["object","string","null"]""", provenance.GetProperty("type").GetRawText());
        Assert.Equal(
            "Server-stamped author/how/when for this entry. Downgraded to an inert JSON string if the stored "
            + "blob is not well-formed JSON.",
            provenance.GetProperty("description").GetString());
    }

    [Fact(DisplayName = "the generated schema says what the hand-written one said, plus two pinned enrichments")]
    public void The_generated_schema_matches_the_hand_written_one_semantically()
    {
        using var handWritten = JsonDocument.Parse(HandWrittenSchema);

        var differences = new List<string>();
        Compare(handWritten.RootElement, Schema(Emit(Fixture())), "", differences);

        Assert.Equal(ExpectedSchemaEnrichments, differences);
    }

    [Fact(DisplayName = "every description the hand-written schema carried survives verbatim in the generated one")]
    public void Every_hand_written_description_survives()
    {
        using var handWritten = JsonDocument.Parse(HandWrittenSchema);
        var prose = new List<string>();
        Descriptions(handWritten.RootElement, prose);

        var carried = new List<string>();
        Descriptions(Schema(Emit(Fixture())), carried);

        Assert.Equal(10, prose.Count);
        foreach (var text in prose) Assert.Contains(text, carried);
    }

    [Fact(DisplayName = "an underivable property with NO declared fragment is still refused, naming the property")]
    public void An_underivable_property_without_a_fragment_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(fragment: "")), "APILITE007");

        Assert.Contains("'provenance'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("System.Text.Json.JsonElement", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("[McpSchemaFragment]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a fragment over a type the generator CAN derive is refused, so it can never shadow one")]
    public void A_fragment_over_a_derivable_type_is_refused()
    {
        var reported = Only(
            Diagnostics(Fixture(cursorFragment: """[McpSchemaFragment("{\"type\":\"string\"}")]""")),
            "APILITE007");

        Assert.Contains("'cursor'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("CAN derive", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a fragment this generator cannot read is refused, naming the property and the fault")]
    [InlineData("\\\"type\\\": \\\"string\\\"", "not a JSON object")]
    [InlineData("{}", "empty object")]
    [InlineData("{\\\"type\\\":\\\"object\\\",\\\"description\\\":\\\"x\\\"}", "[McpSchemaProse]")]
    [InlineData("{\\\"type\\\":\\\"object\\\"} trailing", "after the closing brace")]
    [InlineData("{\\\"type\\\":}", "begins no JSON value")]
    [InlineData("{\\\"type\\\":\\\"object\\\"", "never closed")]
    public void An_unreadable_fragment_is_refused(string body, string expected)
    {
        var reported = Only(
            Diagnostics(Fixture(fragment: $"""[McpSchemaFragment("{body}")]""")), "APILITE007");

        Assert.Contains("'provenance'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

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

    private static void Descriptions(JsonElement node, List<string> into)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        foreach (var member in node.EnumerateObject())
        {
            if (member.Name == "description" && member.Value.ValueKind == JsonValueKind.String)
                into.Add(member.Value.GetString()!);
            else Descriptions(member.Value, into);
        }
    }

    private static void Compare(JsonElement handWritten, JsonElement generated, string path, List<string> diff)
    {
        var at = path.Length == 0 ? "(root)" : path;

        foreach (var facet in new[] { "type", "format", "const", "description" })
        {
            var left = Facet(handWritten, facet);
            var right = Facet(generated, facet);
            if (left != right) diff.Add($"{at}: {facet} hand-written={left} generated={right}");
        }

        var leftRequired = Names(handWritten, "required");
        var rightRequired = Names(generated, "required");
        if (!leftRequired.SequenceEqual(rightRequired, StringComparer.Ordinal))
            diff.Add($"{at}: required hand-written=[{string.Join(",", leftRequired)}] "
                + $"generated=[{string.Join(",", rightRequired)}]");

        var leftProps = Properties(handWritten);
        var rightProps = Properties(generated);
        if (!leftProps.SequenceEqual(rightProps, StringComparer.Ordinal))
            diff.Add($"{at}: properties hand-written=[{string.Join(",", leftProps)}] "
                + $"generated=[{string.Join(",", rightProps)}]");

        foreach (var name in leftProps.Intersect(rightProps, StringComparer.Ordinal))
            Compare(
                handWritten.GetProperty("properties").GetProperty(name),
                generated.GetProperty("properties").GetProperty(name),
                path.Length == 0 ? name : $"{path}.{name}", diff);

        foreach (var nested in new[] { "items", "additionalProperties" })
        {
            var left = handWritten.TryGetProperty(nested, out var li);
            var right = generated.TryGetProperty(nested, out var ri);
            if (left != right)
                diff.Add($"{at}: {nested} hand-written={(left ? "present" : "absent")} "
                    + $"generated={(right ? "present" : "absent")}");
            else if (left) Compare(li, ri, $"{path}.{nested}", diff);
        }
    }

    private static string Facet(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) ? value.GetRawText() : "(absent)";

    private static List<string> Names(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(x => x.GetString() ?? "").OrderBy(x => x, StringComparer.Ordinal)]
            : [];

    private static List<string> Properties(JsonElement node) =>
        node.TryGetProperty("properties", out var value) && value.ValueKind == JsonValueKind.Object
            ? [.. value.EnumerateObject().Select(p => p.Name).OrderBy(x => x, StringComparer.Ordinal)]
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
        GeneratorCompileHarness.Compile("FxShapes", source, Framework);

    private static readonly MetadataReference[] Framework = GeneratorCompileHarness.FrameworkReferences();

    private static string Fixture(
        string fragment = """[McpSchemaFragment("{\"type\": [\"object\",\"string\",\"null\"]}")]""",
        string cursorFragment = "") =>
        FixtureTemplate
            .Replace("{FRAGMENT}", fragment, StringComparison.Ordinal)
            .Replace("{CURSORFRAGMENT}", cursorFragment, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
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

            public sealed record ClaimBlock
            {
                [McpSchemaProse("held | released | lapsed | revoked. `lapsed` means the holder stopped renewing — the item is free and was interrupted.")]
                public required string State { get; init; }

                [McpSchemaProse("state == held, as a boolean, so the common branch needs no string comparison.")]
                public required bool Held { get; init; }

                [McpSchemaProse("The handle on this claim. KEEP IT: presenting it is the ONLY way to extend or release the lease.")]
                public required string ClaimToken { get; init; }

                public required string HolderLabel { get; init; }

                public required string HolderUserId { get; init; }

                public string? HolderAgentRunId { get; init; }

                public required string ClaimedAt { get; init; }

                [McpSchemaProse("yyyy-MM-ddTHH:mm:ssZ.")]
                public required string ExpiresAt { get; init; }

                [McpSchemaProse("Non-null ⇒ the holder deliberately FINISHED. Null with a past expiresAt ⇒ it LAPSED — the holder died or stalled.")]
                public string? ReleasedAt { get; init; }

                [McpSchemaProse("One generation of lineage: who held this item before the current holder took it over.")]
                public string? PreviousHolderLabel { get; init; }

                public string? PreviousLapsedAt { get; init; }
            }

            public sealed record BodyDescriptor
            {
                public required bool Present { get; init; }

                public required int Length { get; init; }

                [McpSchemaProse("true when the prose rendering shortened this body; the prose carries an explicit marker naming the same lengths.")]
                public required bool TruncatedInText { get; init; }
            }

            [McpEnvelope]
            public sealed record ReadEnvelope
            {
                public int SchemaVersion => 1;

                public string Type => "work_item";

                [McpSchemaProse("the AGENT LEASE on this item, or null when it has never been claimed. Present-and-null rather than absent, so 'unclaimed' and 'this server does not report claims' stay different observations. A lease is NOT a status and changes none.")]
                public ClaimBlock? Claim { get; init; }

                [McpSchemaProse("One descriptor per long-text field — presence and true length, never the text. The text itself is in the prose content; pass field= to task.read for one body in full.")]
                public required IReadOnlyDictionary<string, BodyDescriptor> Bodies { get; init; }

                {FRAGMENT}
                [McpSchemaProse("Server-stamped author/how/when for this entry. Downgraded to an inert JSON string if the stored blob is not well-formed JSON.")]
                public JsonElement Provenance { get; init; }

                {CURSORFRAGMENT}
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
                public string? Cursor { get; init; }

                [JsonIgnore]
                public Guid WorkspaceId => Guid.Empty;

                [JsonIgnore]
                public Guid ProjectId => Guid.Empty;

                [JsonIgnore]
                public Guid Id => Guid.Empty;
            }

            public static class ReadEnvelopeView
            {
                public static string Render(ReadEnvelope envelope) => "";
            }

            [JsonSerializable(typeof(ReadEnvelope))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.read",
                    Description = "read one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ReadEnvelopeView),
                    Serialized = typeof(ThingJson),
                    Arguments = ["id = id"])]
                public Task<Neemle.Api.Lite.Outcome<ReadEnvelope>> Read([CurrentUser] Guid userId, Guid id) =>
                    Task.FromResult(new Neemle.Api.Lite.Outcome<ReadEnvelope>());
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
