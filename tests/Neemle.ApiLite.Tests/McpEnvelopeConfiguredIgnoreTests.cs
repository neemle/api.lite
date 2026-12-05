using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-61: the outputSchema of an [McpEnvelope] leaves out what the codec leaves out. The ignore attributes the build
// configures (JsonLiteIgnoreAttributes) reach the schema walk through the bindings, a condition is read by the NAME of
// the enum field it stands for (an enum of the consumer's own may number Always as 7, or as 2), and an attribute is
// matched by the name the codec spells it with.
[Trait("Layer", "Unit")]
public sealed class McpEnvelopeConfiguredIgnoreTests
{
    private const string Header =
        "#nullable enable\nusing System; using System.Collections.Generic; using Neemle.ApiLite;\n";

    private static JsonElement Build(string source, params string[] ignoreNames)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeConfiguredIgnore", Header + source, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var settings = new McpSchemaSettings(
            MapProse.Default, [.. WireMembers.DefaultIgnoreNames, .. ignoreNames]);
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), settings,
            compilation.GetTypeByMetadataName("Wire.Env")!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    private static string[] Names(JsonElement node, string member) =>
        [.. node.GetProperty(member).EnumerateArray().Select(e => e.GetString()!)];

    [Fact(DisplayName = "a configured ignore attribute takes the member out of the schema, and the defaults do not")]
    public void A_configured_name_decides()
    {
        const string source = """
            namespace Wire
            {
                [AttributeUsage(AttributeTargets.Property)] public sealed class HideAttribute : Attribute { }
                [McpEnvelope] public sealed class Env
                {
                    public int Kept { get; init; }
                    [Hide] public int Hidden { get; init; }
                }
            }
            """;

        var plain = Build(source);
        var configured = Build(source, "Wire.HideAttribute");

        Assert.Equal(["kept", "hidden"], Names(plain, "required"));
        Assert.Equal(["kept"], Names(configured, "required"));
        Assert.False(configured.GetProperty("properties").TryGetProperty("hidden", out _));
    }

    [Fact(DisplayName = "a condition is read by its enum field name: Always numbered 2 drops, WhenWritingNull "
                        + "numbered 1 is optional, Never numbered 3 keeps")]
    public void A_custom_numbered_condition_is_read_by_name()
    {
        const string source = """
            namespace Wire
            {
                public enum Cond { WhenWritingNull = 1, Always = 2, Never = 3 }
                [AttributeUsage(AttributeTargets.Property)]
                public sealed class HideAttribute : Attribute { public HideAttribute(Cond condition) { } }
                [McpEnvelope] public sealed class Env
                {
                    public int Kept { get; init; }
                    [Hide(Cond.Always)] public int Dropped { get; init; }
                    [Hide(Cond.WhenWritingNull)] public string? Optional { get; init; }
                    [Hide(Cond.Never)] public int Stays { get; init; }
                }
            }
            """;

        var schema = Build(source, "Wire.HideAttribute");

        Assert.Equal(["kept", "stays"], Names(schema, "required"));
        Assert.False(schema.GetProperty("properties").TryGetProperty("dropped", out _));
        Assert.True(schema.GetProperty("properties").TryGetProperty("optional", out _));
    }

    [Fact(DisplayName = "an attribute in a namespace named with a keyword is matched by the name the codec "
                        + "spells it with")]
    public void A_keyword_namespace_attribute_matches_as_the_codec_spells_it()
    {
        const string source = """
            namespace @event
            {
                [AttributeUsage(AttributeTargets.Property)] public sealed class HideAttribute : Attribute { }
            }
            namespace Wire
            {
                [McpEnvelope] public sealed class Env
                {
                    public int Kept { get; init; }
                    [@event.Hide] public int Hidden { get; init; }
                }
            }
            """;

        Assert.Equal(["kept"], Names(Build(source, "@event.HideAttribute"), "required"));
        Assert.Equal(["kept", "hidden"], Names(Build(source, "event.HideAttribute"), "required"));
    }

    [Fact(DisplayName = "the bindings carry the effective ignore names the build configures, in the order the "
                        + "codec reads them")]
    public void The_bindings_carry_the_configured_names()
    {
        var options = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = "Wire.HideAttribute",
        });

        Assert.Equal(
            [.. WireMembers.DefaultIgnoreNames.Insert(2, "Wire.HideAttribute")],
            [.. ApiLiteBindings.From(options.GlobalOptions).IgnoreNames]);
        Assert.Equal(
            [.. WireMembers.DefaultIgnoreNames],
            [.. ApiLiteBindings.From(BuildProperties.None.GlobalOptions).IgnoreNames]);
    }

    private const string Tool = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            [AttributeUsage(AttributeTargets.Property)] public sealed class HideAttribute : Attribute { }
            [McpEnvelope] public sealed class Env
            {
                public int Kept { get; init; }
                [Hide] public int Hidden { get; init; }
            }
            public static class EnvView { public static string Render(Env env) => "ok"; }
            public sealed class EnvController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("env.one", Description = "d", Mask = "not found", View = typeof(EnvView))]
                public Task<Outcome<Env>> One() => Task.FromResult(Outcome<Env>.Ok(new Env()));
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    Task.FromResult<string?>(null);
                public FixtureHost() { }
                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    [Theory(DisplayName = "the tool's published outputSchema follows the build's JsonLiteIgnoreAttributes")]
    [InlineData(null, true)]
    [InlineData("Wire.HideAttribute", false)]
    public void The_published_schema_follows_the_build_property(string? configured, bool hiddenPublished)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeConfiguredTool", Tool, GeneratorCompileHarness.ShippedReferences());
        var properties = new BuildProperties(configured is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["build_property.JsonLiteIgnoreAttributes"] = configured });

        var run = GeneratorCompileHarness.Run(compilation, properties, new McpToolGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var text = string.Concat(run.Output.SyntaxTrees.Select(t => t.ToString()));
        Assert.Contains("\\\"kept\\\"", text, StringComparison.Ordinal);
        Assert.Equal(hiddenPublished, text.Contains("\\\"hidden\\\"", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "under ApiLiteJson=stj the bindings keep the three default ignore names, whose codec reads no "
                        + "configured name")]
    public void The_stj_path_keeps_the_default_names()
    {
        var options = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = "Wire.HideAttribute",
            ["build_property.ApiLiteJson"] = "stj",
        });

        Assert.Equal(
            [.. WireMembers.DefaultIgnoreNames], [.. ApiLiteBindings.From(options.GlobalOptions).IgnoreNames]);
    }
}
