// Provenance: item APIL-60, pass FULL, round 2, exchange Q4
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Q4OverrideSlotRegressionTests
{
    private static readonly BuildProperties StjProperties =
        new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteJson"] = "stj"
        });

    // Q4-01
    //
    // Targets:
    // WireMembers.Ignore
    // WireMembers.Declared
    // McpEnvelopeSchema.Ignoring
    // McpEnvelopeSchema.Object
    //
    // The System.Text.Json schema must describe the
    // System.Text.Json serializer, not JsonLite's
    // inherited ignore policy.
    [Fact]
    public void Stj_schema_must_not_inherit_ignore_from_base_override()
    {
        const string source = """
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Neemle.ApiLite;

namespace Wire
{
public class Parent
{
[JsonIgnore]
public virtual int Value { get; set; }
}

[McpEnvelope]
public sealed class Envelope : Parent
{
public int Sentinel { get; set; }

public override int Value { get; set; }
}

public static class Probe
{
public static string Write()
{
var options = new JsonSerializerOptions
{
PropertyNamingPolicy =
JsonNamingPolicy.CamelCase,

TypeInfoResolver =
new DefaultJsonTypeInfoResolver()
};

return JsonSerializer.Serialize(
new Envelope
{
Sentinel = 7,
Value = 42
},
options);
}
}
}
""";

        var compilation = Compile(source);

        var built = GeneratorCompileHarness.Run(
            compilation,
            StjProperties,
            new SeenMembersGenerator());

        AssertSuccessfulGeneration(built);

        var actualJson = InvokeWriter(built);
        var actualKeys = PropertyNames(actualJson);

        // Canary: establish the serializer's actual behavior
        // before testing the schema.
        Assert.Equal(
            new[] { "sentinel", "value" },
            actualKeys);

        using var payload = JsonDocument.Parse(actualJson);

        Assert.Equal(
            42,
            payload.RootElement.GetProperty("value").GetInt32());

        var schemaKeys = SchemaPropertyNames(
            compilation,
            StjProperties);

        // Expected to FAIL on Q4:
        //
        // Expected: ["sentinel", "value"]
        // Actual: ["sentinel"]
        Assert.Equal(actualKeys, schemaKeys);
    }

    // Q4-02
    //
    // Targets:
    // WireMembers.Ignore
    // McpEnvelopeSchema.Serializable
    // McpEnvelopeSchema.Name
    // McpEnvelopeSchema.Object
    //
    // Never reactivates the slot. Its JSON name still
    // belongs to the slot's root declaration.
    [Fact]
    public void JsonLite_schema_must_use_reactivated_slots_root_name()
    {
        const string source = """
using System.Text.Json.Serialization;
using Neemle.ApiLite;

namespace Wire
{
public class Parent
{
[JsonIgnore]
[JsonPropertyName("root_name")]
public virtual int Value { get; set; }
}

[McpEnvelope]
public sealed class Envelope : Parent
{
public int Sentinel { get; set; }

[JsonIgnore(
Condition = JsonIgnoreCondition.Never)]
public override int Value { get; set; }
}

public static class Probe
{
public static string Write()
{
return JsonLiteHttp.ToJson(
new Envelope
{
Sentinel = 7,
Value = 42
});
}
}
}
""";

        var compilation = Compile(source);

        var built = GeneratorCompileHarness.Run(
            compilation,
            BuildProperties.None,
            new JsonCodecGenerator(),
            new SeenMembersGenerator());

        AssertSuccessfulGeneration(built);

        // Canary: require an actual generated codec.
        Assert.NotEmpty(
            built.Text("ApiLite.JsonCodecs.g.cs"));

        var actualJson = InvokeWriter(built);
        var actualKeys = PropertyNames(actualJson);

        // Establish the effective slot and root-name
        // behavior of the real embedded emitter.
        Assert.Equal(
            new[] { "root_name", "sentinel" },
            actualKeys);

        using var payload = JsonDocument.Parse(actualJson);

        Assert.Equal(
            42,
            payload.RootElement
                .GetProperty("root_name")
                .GetInt32());

        Assert.False(
            payload.RootElement.TryGetProperty(
                "value",
                out _));

        var schema = BuildSchema(
            compilation,
            BuildProperties.None);

        using var schemaDocument = JsonDocument.Parse(schema);

        var schemaKeys = schemaDocument.RootElement
            .GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var requiredKeys = schemaDocument.RootElement
            .GetProperty("required")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        // Expected to FAIL on Q4:
        //
        // Expected: ["root_name", "sentinel"]
        // Actual: ["sentinel", "value"]
        Assert.Equal(actualKeys, schemaKeys);

        // The schema's required properties must also
        // correspond to the actual payload.
        Assert.Equal(actualKeys, requiredKeys);
    }

    // Q4-03
    //
    // Targets:
    // WireMembers.Written
    // SeenMembers.Members
    // SeenMembersGenerator.Render
    // PeerAddedMemberAnalyzer.Check
    //
    // The peer adds a real override that becomes a
    // serialized property under System.Text.Json.
    [Fact]
    public void Stj_peer_added_override_must_be_reported()
    {
        const string source = """
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Neemle.ApiLite;

namespace Wire
{
public class Parent
{
[JsonIgnore]
public virtual int Value { get; set; }
}

[McpEnvelope]
public sealed partial class Envelope : Parent
{
public int Sentinel { get; set; }
}

public static class Probe
{
public static string Write()
{
var options = new JsonSerializerOptions
{
PropertyNamingPolicy =
JsonNamingPolicy.CamelCase,

TypeInfoResolver =
new DefaultJsonTypeInfoResolver()
};

return JsonSerializer.Serialize(
new Envelope
{
Sentinel = 7,
Value = 42
},
options);
}
}
}
""";

        const string peerSource = """
namespace Wire
{
public sealed partial class Envelope
{
public override int Value { get; set; }
}
}
""";

        var compilation = Compile(source);

        // Negative control: without the peer, Value
        // is genuinely absent from the wire.
        var original = GeneratorCompileHarness.Run(
            compilation,
            StjProperties,
            new SeenMembersGenerator());

        AssertSuccessfulGeneration(original);

        Assert.Equal(
            new[] { "sentinel" },
            PropertyNames(InvokeWriter(original)));

        Assert.Empty(
            PeerTestDoubles.Analyze(
                original.Output,
                new PeerAddedMemberAnalyzer()));

        // The peer and the manifest generator run in
        // the SAME driver. Neither sees the other's output.
        var peered = GeneratorCompileHarness.Run(
            compilation,
            StjProperties,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(
                peerSource,
                "PeerOverride.g.cs"));

        AssertSuccessfulGeneration(peered);

        // Canaries: establish that the real manifest
        // exists and did not see the peer's override.
        Assert.Equal(
            "",
            ManifestEntry(peered.Output, "Wire.Parent"));

        Assert.Equal(
            "Sentinel",
            ManifestEntry(peered.Output, "Wire.Envelope"));

        var finalType = peered.Output.GetTypeByMetadataName(
            "Wire.Envelope");

        Assert.NotNull(finalType);

        var addedOverride = Assert.Single(
            finalType!.GetMembers("Value")
                .OfType<IPropertySymbol>());

        Assert.True(addedOverride.IsOverride);
        Assert.NotNull(addedOverride.OverriddenProperty);

        // Establish that the final wire shape differs
        // from the original wire shape.
        Assert.Equal(
            new[] { "sentinel", "value" },
            PropertyNames(InvokeWriter(peered)));

        var reports = PeerTestDoubles.Analyze(
            peered.Output,
            new PeerAddedMemberAnalyzer());

        // An analyzer crash is not a valid report.
        Assert.DoesNotContain(
            reports,
            diagnostic => diagnostic.Id == "AD0001");

        // Expected to FAIL on Q4:
        // no APILITE031 diagnostic is produced.
        Assert.Contains(
            reports,
            diagnostic =>
            diagnostic.Id == "APILITE031"
                && diagnostic.GetMessage().Contains(
                "Wire.Envelope",
                StringComparison.Ordinal)
                && diagnostic.GetMessage().Contains(
                "Value",
                StringComparison.Ordinal));
    }

    private static CSharpCompilation Compile(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Q4OverrideSlots",
            source,
            GeneratorCompileHarness.PlatformReferences());

        AssertNoErrors(compilation.GetDiagnostics());

        return compilation;
    }

    private static void AssertSuccessfulGeneration(
        GeneratorCompileHarness.Outcome built)
    {
        Assert.All(
            built.Result.Results,
            result => Assert.Null(result.Exception));

        AssertNoErrors(built.Diagnostics);
        AssertNoErrors(built.Output.GetDiagnostics());
    }

    private static void AssertNoErrors(
        IEnumerable<Diagnostic> diagnostics)
    {
        var errors = diagnostics
            .Where(
            diagnostic =>
            diagnostic.Severity ==
            DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .ToArray();

        Assert.Empty(errors);
    }

    private static string BuildSchema(
        Compilation compilation,
        BuildProperties properties)
    {
        var envelope = compilation.GetTypeByMetadataName(
            "Wire.Envelope");

        Assert.NotNull(envelope);

        var bindings = ApiLiteBindings.From(
            properties.GlobalOptions);

        var settings = new McpSchemaSettings(
            "",
            bindings.IgnoreNames);

        var fragment = McpEnvelopeSchema.Build(
            compilation,
            new Dictionary<SyntaxTree, SemanticModel>(),
            settings,
            envelope!,
            out var error);

        Assert.True(
            fragment is not null,
            error);

        // Build returns an object's JSON members
        // without the surrounding braces.
        return "{" + fragment + "}";
    }

    private static string[] SchemaPropertyNames(
        Compilation compilation,
        BuildProperties properties)
    {
        var schema = BuildSchema(
            compilation,
            properties);

        using var document = JsonDocument.Parse(schema);

        return document.RootElement
            .GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] PropertyNames(string json)
    {
        using var document = JsonDocument.Parse(json);

        return document.RootElement
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static string InvokeWriter(
        GeneratorCompileHarness.Outcome built)
    {
        var assembly =
            GeneratorCompileHarness.EmitAndLoad(built);

        var probe = assembly.GetType(
            "Wire.Probe",
            throwOnError: true)!;

        var writer = probe.GetMethod("Write");

        Assert.NotNull(writer);

        return Assert.IsType<string>(
            writer!.Invoke(null, null));
    }

    private static string? ManifestEntry(
        Compilation compilation,
        string metadataName)
    {
        var key =
            "Neemle.ApiLite.SeenMembers.v1:" + metadataName;

        foreach (var attribute in
            compilation.Assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString()
                != "System.Reflection.AssemblyMetadataAttribute")
            {
                continue;
            }

            if (attribute.ConstructorArguments.Length != 2)
            {
                continue;
            }

            if (attribute.ConstructorArguments[0].Value
                is string recordedKey
                    && recordedKey == key)
            {
                return attribute.ConstructorArguments[1].Value
                    as string;
            }
        }

        return null;
    }
}
