using System.Reflection;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-44: under ApiLitePreCompile=true the pre-compile runner writes the generated files, so every generator of the
// package stands down in the compiler. The registry below is found by reflection, so a generator added later is held
// to the same rule without anyone remembering to list it.
[Trait("Layer", "Unit")]
public sealed class PreCompileStandDownTests
{
    private const string GeneratorAttribute = "Microsoft.CodeAnalysis.GeneratorAttribute";
    private const string Key = "build_property.ApiLitePreCompile";

    // One source that makes every generator of the package write something: a REST body with a validation rule and a
    // codec root (validation, endpoints, OpenAPI, registration, codecs, manifest) and an MCP tool on a host.
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public sealed record Thing([property: Required] Guid Id, string Name);

            [McpEnvelope]
            public sealed record Card(string Name, int Count);

            public static class CardView
            {
                public static string Render(Card card) => card.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Card))]
            public sealed class WireJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                private static readonly System.Text.Json.JsonSerializerOptions Options = new()
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                };

                public static WireJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) =>
                    Options.GetTypeInfo(type);

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Card> Card =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Card>)Options.GetTypeInfo(typeof(Card));
            }

            [ApiController("things")]
            public sealed class ThingsController
            {
                [Post("")]
                public Task<Outcome<Thing>> Echo(Thing body) => Task.FromResult(Outcome<Thing>.Ok(body));

                [McpTool("things.sample", Description = "a fixed card", Mask = "Card unavailable",
                    View = typeof(CardView), Serialized = typeof(WireJson))]
                [Get("sample")]
                public Task<Outcome<Card>> Sample() => Task.FromResult(Outcome<Card>.Ok(new Card("a", 1)));
            }

            [McpToolHost]
            public partial class WireMcp : McpHost;
        }
        """;

    private static Type[] GeneratorTypes() =>
    [
        .. typeof(SeenMembersGenerator).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == GeneratorAttribute))
            .OrderBy(t => t.FullName, StringComparer.Ordinal),
    ];

    public static TheoryData<string> GeneratorNames => new(GeneratorTypes().Select(t => t.FullName!));

    private sealed record Seen(string Sources, string Diagnostics);

    // Every generator of the assembly, driven together over the fixture the way the compiler would, under the given
    // value of the property (null: not set); each generator's own sources and reported diagnostics, by type name.
    private static Dictionary<string, Seen> Drive(string? value)
    {
        var properties = value is null
            ? BuildProperties.None
            : new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal) { [Key] = value });
        var generators = GeneratorTypes().Select(t => (IIncrementalGenerator)Activator.CreateInstance(t)!).ToArray();
        var compilation = GeneratorCompileHarness.Compile(
            "StandDown", Fixture, GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, properties, generators);
        return run.Result.Results.ToDictionary(
            r => r.Generator.GetGeneratorType().FullName!,
            r => new Seen(
                string.Join("\n", r.GeneratedSources.Select(s => s.HintName + "\n" + s.SourceText)
                    .Order(StringComparer.Ordinal)),
                string.Join("\n", r.Diagnostics.Select(d => d.ToString()).Order(StringComparer.Ordinal))));
    }

    private static readonly Lazy<Dictionary<string, Seen>> Default = new(() => Drive(null));
    private static readonly Lazy<Dictionary<string, Seen>> Explicit = new(() => Drive("false"));
    private static readonly Lazy<Dictionary<string, Seen>> Down = new(() => Drive("true"));

    [Fact(DisplayName = "the registry finds every generator of the package, and the driver ran each of them")]
    public void The_registry_is_not_vacuous()
    {
        var names = GeneratorTypes().Select(t => t.FullName!).ToArray();
        Assert.True(names.Length >= 7, string.Join(", ", names));
        Assert.Equal(names.Order(StringComparer.Ordinal), Down.Value.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(names.Order(StringComparer.Ordinal), Default.Value.Keys.Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "a generator writes nothing and reports nothing under ApiLitePreCompile=true, and is "
                          + "unchanged by ApiLitePreCompile=false")]
    [MemberData(nameof(GeneratorNames))]
    public void A_generator_stands_down(string generator)
    {
        var plain = Default.Value[generator];
        // The protocol generator writes only for a protocol marker, and the fixture has none.
        if (generator == typeof(ProtocolGenerator).FullName)
            Assert.Equal(new Seen("", ""), plain);
        else
            Assert.True(plain.Sources.Length > 0,
                generator + " writes nothing over the fixture, so its standing down would prove nothing");

        Assert.Equal(plain, Explicit.Value[generator]);

        var down = Down.Value[generator];
        Assert.True(down.Sources.Length == 0, generator + " still writes under ApiLitePreCompile=true");
        Assert.True(down.Diagnostics.Length == 0,
            generator + " still reports under ApiLitePreCompile=true: " + down.Diagnostics);
    }

    private sealed class Options(string? value) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string result)
        {
            result = value ?? "";
            return value is not null && key == Key;
        }
    }

    [Theory(DisplayName = "the stand-down flag is true for true in any case and for nothing else")]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData(" TRUE ", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData(null, false)]
    public void The_flag_reads_only_true(string? value, bool expected) =>
        Assert.Equal(expected, ApiLiteBindings.From(new Options(value)).PreCompile);

    [Fact(DisplayName = "the package declares the stand-down property to the compiler, and it is the key the runner "
                        + "refuses to forward")]
    public void The_key_is_declared_and_is_the_runners_stand_down_key()
    {
        var declared = XDocument.Load(LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.props"))
            .Descendants("CompilerVisibleProperty").Select(e => (string)e.Attribute("Include")!);
        Assert.Contains(ApiLiteBindings.StandDownKey, declared);
        Assert.Equal("build_property." + ApiLiteBindings.StandDownKey, Key);

        var provider = typeof(Neemle.ApiLite.Runner.Runner).Assembly
            .GetType("Neemle.ApiLite.Runner.GlobalOptionsProvider")!;
        var runnerKey = provider.GetField("StandDownKey", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Equal(ApiLiteBindings.StandDownKey, runnerKey.GetRawConstantValue());
    }

    [Fact(DisplayName = "the pre-compile target never hands the runner the stand-down property")]
    public void The_targets_option_list_has_no_stand_down_entry()
    {
        var included = XDocument.Load(LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.targets"))
            .Descendants("_ApiLiteOption").Select(e => (string)e.Attribute("Include")!).ToArray();
        Assert.True(included.Length > 20, "the option list was not found: " + included.Length);
        Assert.DoesNotContain(included, i => i.Contains("PreCompile", StringComparison.OrdinalIgnoreCase));
    }
}
