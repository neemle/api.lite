using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// SeenMembersGenerator writes the manifest of the members the ApiLite generators saw (APIL-57): one assembly-metadata
// entry per source-declared type of the body graph, and the effective ignore names under the #ignore key. The lists are
// SeenMembers.Members (pinned against the emitted codec in SeenMembersPredicateTests), so these tests pin what the
// generator adds: which types get an entry, the key, the value format, the input it reads, when it writes nothing, and
// that it does not depend on the JSON path.
[Trait("Layer", "Unit")]
public sealed class SeenMembersGeneratorTests
{
    private const string Prefix = "Neemle.ApiLite.SeenMembers.v1:";
    private const string IgnoreKey = Prefix + "#ignore";

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    private const string Controller = """
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }
        }
        """;

    // Body is a root; Base, Payload`1, Outer+Inside and Hollow are reached from it. Outer is only the container of a
    // reached type and has no entry. Secret is skipped by the built-in WireIgnore; Hidden is not public.
    private const string Shapes = """
        namespace Wire
        {
            public class Base { public int Id { get; set; } }

            public partial class Body : Base
            {
                public string? Name { get; set; }
                public Payload<int> Inner { get; set; } = new();
                public Outer.Inside Nested { get; set; } = new();
                public Hollow Empty { get; set; } = new();
                [WireIgnore] public int Secret { get; set; }
            }

            public sealed class Payload<T> { public T? Value { get; set; } }

            public class Outer { public sealed class Inside { public int Z { get; set; } } }

            public sealed class Hollow { internal int Hidden { get; set; } }
        }
        """;

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("Manifest", Header + source, GeneratorCompileHarness.PlatformReferences());

    private static BuildProperties Props(params (string Key, string Value)[] values) =>
        new(values.ToDictionary(v => "build_property." + v.Key, v => v.Value, StringComparer.Ordinal));

    private static GeneratorCompileHarness.Outcome Run(CSharpCompilation compilation, BuildProperties properties) =>
        GeneratorCompileHarness.Run(compilation, properties, new SeenMembersGenerator());

    private static GeneratorCompileHarness.Outcome Run(CSharpCompilation compilation) =>
        Run(compilation, BuildProperties.None);

    // The manifest as the compiler reads it back: every AssemblyMetadata attribute of the output assembly whose key
    // starts with the manifest prefix. A key twice is a failure, not a last-wins.
    private static Dictionary<string, string> Manifest(Compilation output)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in output.Assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != "System.Reflection.AssemblyMetadataAttribute") continue;
            var key = (string)attribute.ConstructorArguments[0].Value!;
            if (!key.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            Assert.True(entries.TryAdd(key, (string?)attribute.ConstructorArguments[1].Value ?? ""), $"{key} twice");
        }
        return entries;
    }

    private static Dictionary<string, string> Types(Dictionary<string, string> manifest) =>
        manifest.Where(e => e.Key != IgnoreKey).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

    private static void NoErrors(GeneratorCompileHarness.Outcome outcome) =>
        Assert.Empty(outcome.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()));

    [Fact(DisplayName = "one entry per source type of the graph, a base type its own, a hollow type an empty value")]
    public void Each_type_of_the_graph_has_an_entry_with_its_own_members()
    {
        var outcome = Run(Compile(Shapes + Controller));
        NoErrors(outcome);

        Assert.Equal(
            new Dictionary<string, string>
            {
                [Prefix + "Wire.Base"] = "Id",
                [Prefix + "Wire.Body"] = "Empty,Inner,Name,Nested",
                [Prefix + "Wire.Hollow"] = "",
                [Prefix + "Wire.Outer+Inside"] = "Z",
                [Prefix + "Wire.Payload`1"] = "Value",
            }.OrderBy(e => e.Key, StringComparer.Ordinal),
            Types(Manifest(outcome.Output)).OrderBy(e => e.Key, StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the key keeps the arity of a generic type and writes a nested type as Outer+Inner")]
    public void Generic_and_nested_types_are_keyed_by_metadata_name()
    {
        var manifest = Manifest(Run(Compile(Shapes + Controller)).Output);

        Assert.Equal("Value", manifest[Prefix + "Wire.Payload`1"]);
        Assert.Equal("Z", manifest[Prefix + "Wire.Outer+Inside"]);
        Assert.DoesNotContain(Prefix + "Wire.Payload", manifest.Keys);
        Assert.DoesNotContain(Prefix + "Wire.Inside", manifest.Keys);
        Assert.DoesNotContain(manifest.Keys, k => k.Contains("Payload<", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the #ignore entry carries the effective ignore names in the helper's order, never sorted")]
    public void The_ignore_entry_is_the_effective_names_in_precedence_order()
    {
        var properties = Props(("JsonLiteIgnoreAttributes", "Zed.HideAttribute;Alpha.HideAttribute"));
        var manifest = Manifest(Run(Compile(Shapes + Controller), properties).Output);

        var expected = JsonCodecGenerator.EffectiveIgnoreNames(properties.GlobalOptions);
        var value = manifest[IgnoreKey];
        Assert.Equal(string.Join(",", expected), value);

        var names = value.Split(',');
        Assert.True(Array.IndexOf(names, "Zed.HideAttribute") < Array.IndexOf(names, "Alpha.HideAttribute"));
        Assert.Equal("Neemle.ApiLite.WireIgnoreAttribute", names[^1]);
        Assert.NotEqual(string.Join(",", names.Order(StringComparer.Ordinal)), value);
    }

    [Fact(DisplayName = "an empty graph writes no file")]
    public void An_empty_graph_emits_nothing()
    {
        var outcome = Run(Compile("namespace Wire { public sealed class Alone { public int A { get; set; } } }"));

        Assert.Empty(outcome.Result.Results.Single().GeneratedSources);
        Assert.Empty(Manifest(outcome.Output));
    }

    [Fact(DisplayName = "a configured-only root (no controller) gets its entry; without the property there is no file")]
    public void A_configured_root_attribute_puts_its_type_in_the_manifest()
    {
        const string source = """
            namespace Wire
            {
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class TaggedAttribute : Attribute { }

                [Tagged]
                public sealed class Cfg { public int X { get; set; } public string? Y { get; set; } }
            }
            """;

        var configured = Run(Compile(source), Props(("JsonLiteRootAttributes", "Wire.TaggedAttribute")));
        Assert.Equal(
            new[] { new KeyValuePair<string, string>(Prefix + "Wire.Cfg", "X,Y") },
            Types(Manifest(configured.Output)).ToArray());

        var plain = Run(Compile(source));
        Assert.Empty(plain.Result.Results.Single().GeneratedSources);
    }

    [Fact(DisplayName = "a member a peer generator adds is not listed (the final compilation would list it)")]
    public void A_member_a_peer_generator_adds_is_not_in_the_manifest()
    {
        var peer = new PeerMember("Wire", "Body", "Extra");
        var outcome = PeerTestDoubles.Run(
            Compile(Shapes + Controller), BuildProperties.None, peer, PeerTestDoubles.DefaultHintName,
            new SeenMembersGenerator());

        var body = outcome.Output.GetTypeByMetadataName("Wire.Body")!;
        Assert.Contains(body.GetMembers("Extra"), m => m is IPropertySymbol);
        Assert.Equal("Empty,Inner,Name,Nested", Manifest(outcome.Output)[Prefix + "Wire.Body"]);

        // The double is effective: the same generator over the compilation that already holds the member lists it, so
        // a writer that read the final compilation would be caught by the assertion above.
        var manifestTrees = outcome.Output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(SeenMembersGenerator.HintName, StringComparison.Ordinal));
        var withoutManifest = (CSharpCompilation)outcome.Output.RemoveSyntaxTrees(manifestTrees);
        var control = Run(withoutManifest);
        Assert.Equal("Empty,Extra,Inner,Name,Nested", Manifest(control.Output).GetValueOrDefault(Prefix + "Wire.Body"));
    }

    [Fact(DisplayName = "the same member written by the materializer double is a source member and is listed")]
    public void A_member_a_peer_materializes_before_the_compiler_is_in_the_manifest()
    {
        var peer = new PeerMember("Wire", "Body", "Extra");
        var compilation = PeerTestDoubles.Materialize(Compile(Shapes + Controller), peer);

        Assert.Equal("Empty,Extra,Inner,Name,Nested", Manifest(Run(compilation).Output)[Prefix + "Wire.Body"]);
    }

    [Fact(DisplayName = "a second run re-uses the cached step; an unrelated edit leaves the step output unchanged")]
    public void The_manifest_step_is_incremental()
    {
        var compilation = Compile(Shapes + Controller);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new ISourceGenerator[] { new SeenMembersGenerator().AsSourceGenerator() },
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

        driver = driver.RunGenerators(compilation);
        Assert.All(Reasons(driver), r => Assert.Equal(IncrementalStepRunReason.New, r));

        driver = driver.RunGenerators(compilation);
        Assert.All(Reasons(driver), r => Assert.Equal(IncrementalStepRunReason.Cached, r));

        var edited = compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Wire { public sealed class Unrelated { public int U; } }"));
        driver = driver.RunGenerators(edited);
        Assert.All(Reasons(driver), r => Assert.Equal(IncrementalStepRunReason.Unchanged, r));
        Assert.Single(driver.GetRunResult().Results.Single().GeneratedSources);

        static IncrementalStepRunReason[] Reasons(GeneratorDriver driver)
        {
            var steps = driver.GetRunResult().Results.Single().TrackedSteps[SeenMembersGenerator.ManifestStep];
            var reasons = steps.SelectMany(s => s.Outputs).Select(o => o.Reason).ToArray();
            Assert.NotEmpty(reasons);
            return reasons;
        }
    }

    [Fact(DisplayName = "the manifest does not depend on ApiLiteJson: stj yields the same file")]
    public void The_manifest_is_the_same_under_stj()
    {
        var compilation = Compile(Shapes + Controller);
        var jsonLite = Run(compilation);
        var stj = Run(compilation, Props(("ApiLiteJson", "stj")));

        var text = jsonLite.Text(SeenMembersGenerator.HintName);
        Assert.Contains(Prefix + "Wire.Body", text);
        Assert.Equal(text, stj.Text(SeenMembersGenerator.HintName));
    }

    // A configured attribute whose enum numbers Always as 7: the codec drops the member by the enum FIELD NAME, and the
    // manifest, which reads the same names, must not list what the codec drops. (No code of this leaf hands a
    // configured name list to McpEnvelopeSchema.Ignoring, so the envelope half of the line is carried by the leaf that
    // does.)
    [Fact(DisplayName = "a custom enum numbered Always = 7: the manifest lists no member the codec drops")]
    public void The_manifest_lists_nothing_the_codec_drops_under_a_custom_numbered_condition()
    {
        const string source = """
            namespace Wire
            {
                public enum Cond { Never = 0, Always = 7, WhenWritingNull = 8 }

                [AttributeUsage(AttributeTargets.Property)]
                public sealed class HideAttribute : Attribute { public HideAttribute(Cond condition) { } }

                public sealed class Body
                {
                    public int Kept { get; set; }
                    [Hide(Cond.Always)] public int Dropped { get; set; }
                    [Hide(Cond.WhenWritingNull)] public int Conditional { get; set; }
                    [Hide(Cond.Never)] public int Never { get; set; }
                }
            }
            """;
        var properties = Props(("JsonLiteIgnoreAttributes", "Wire.HideAttribute"), ("JsonLiteNaming", "AsDeclared"));
        var outcome = GeneratorCompileHarness.Run(
            Compile(source + Controller), properties, new JsonCodecGenerator(), new SeenMembersGenerator());

        var codec = GeneratorCompileHarness.Flat(outcome.Text(JsonCodecGenerator.HintName));
        var written = Regex.Matches(codec, "WritePropertyName\\(\"(?<name>[^\"]*)\"\\)")
            .Select(m => m.Groups["name"].Value).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Conditional", "Kept", "Never"], written);

        Assert.Equal("Conditional,Kept,Never", Manifest(outcome.Output)[Prefix + "Wire.Body"]);
    }
}
