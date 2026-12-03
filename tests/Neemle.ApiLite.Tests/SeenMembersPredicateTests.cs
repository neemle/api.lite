using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite.Emit;
using Xunit;

namespace Neemle.ApiLite.Tests;

// SeenMembers.Members is the ONE predicate behind the manifest of members the ApiLite generators saw (APIL-57) and the
// analyzer that diffs the final symbols against it (APIL-52). Its truth is the JSON the generated codec writes:
// json.lite keeps the member list of its plan internal, so the oracle here is the codec the REAL JsonCodecGenerator
// emits for a corpus, read as the property names its writer method writes. Three named tests pin it:
//   CONTAINMENT  every member a writer writes is listed by Members over the type and its source bases (the security
//                floor: a wire member the predicate leaves out could hide a member a peer added);
//   EXACTNESS    what Members lists beyond the writer is exactly the row's allowance, empty unless the row is named in
//                Allowances (a peer-added member the predicate over-includes would be reported, so precision matters);
//   CANARY       every corpus type has a writer and it writes its sentinel member, so a changed render format fails
//                loudly and never passes by finding nothing.
// The corpus declares no name attributes: with JsonLiteNaming=AsDeclared a written name is then the member's name.
[Trait("Layer", "Unit")]
public sealed class SeenMembersPredicateTests
{
    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        """;

    private const string ConfiguredIgnoreNames =
        "Wire.HideAttribute;Wire.ShadeAttribute;Wire.Holder+NestedHideAttribute";

    // The roots of the corpus: one REST action per type, so each is a body and has a writer of its own.
    private static readonly string[] Rows =
    [
        "PlainRow", "RecordRow", "VisibilityRow", "SetterOnlyRow", "BaseRow", "DerivedRow", "NewRow", "NewIgnoredRow",
        "GenericDerivedRow", "JsonLiteIgnoreRow", "StjIgnoreRow", "WireIgnoreRow", "CustomIgnoreRow", "PrecedenceRow",
        "ReverseOrderRow", "UnsupportedRow",
    ];

    // What Members may list beyond the writer, by row, each with the planner rule that makes the writer leave it out.
    private static readonly Dictionary<string, string[]> Allowances = new()
    {
        // A1: json.lite drops a member whose type it cannot serialize (Planner.Visit returns null, JSONLITE001); a
        // predicate that reads symbols and not the planner's type walk cannot judge it.
        ["UnsupportedRow"] = ["Callback"],
        // A2: the planner records a derived `new` member's name before it reads its ignore, so a hidden base member of
        // that name is not written when the derived member is ignored Always (Planner.cs seen.Add, then Ignore); the
        // base type's own entry lists it.
        ["NewIgnoredRow"] = ["BaseOnly"],
    };

    private const string Corpus = """
        namespace Wire
        {
            public enum Cond { Never = 0, Always = 7, WhenWritingNull = 8, WhenWritingDefault = 9 }
            public enum Other { Maybe = 1 }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAttribute : Attribute
            {
                public HideAttribute() { }
                public HideAttribute(Cond condition) => Condition = condition;
                public Cond Condition { get; set; } = Cond.Always;
            }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class ShadeAttribute : Attribute { public ShadeAttribute(Other other) { } }

            public static class Holder
            {
                [AttributeUsage(AttributeTargets.Property)]
                public sealed class NestedHideAttribute : Attribute { }
            }

            public sealed class PlainRow
            {
                public int Sentinel { get; set; }
                public int Settable { get; set; }
                public int GetOnly { get; } = 1;
                public int InitOnly { get; init; }
                public required int Req { get; set; }
            }

            public sealed record RecordRow(int A, string B) { public int Sentinel { get; set; } }

            public interface IFace { int Explicit { get; } }

            public sealed class VisibilityRow : IFace
            {
                public int Sentinel { get; set; }
                internal int Internal { get; set; }
                protected int Protected { get; set; }
                private int Private { get; set; }
                public static int Static { get; set; }
                public int this[int index] => index;
                int IFace.Explicit => 1;
            }

            public sealed class SetterOnlyRow
            {
                public int Sentinel { get; set; }
                public int SetOnly { set { } }
                public int PrivateGet { private get; set; }
            }

            public class BaseRow
            {
                public int Sentinel { get; set; }
                public int BaseOnly { get; set; }
                public virtual int Virt { get; set; }
            }
            public sealed class DerivedRow : BaseRow
            {
                public int DerivedOnly { get; set; }
                public override int Virt { get; set; }
            }
            public sealed class NewRow : BaseRow { public new int BaseOnly { get; set; } }
            public sealed class NewIgnoredRow : BaseRow { [WireIgnore] public new int BaseOnly { get; set; } }
            public class GenericBaseRow<T>
            {
                public int Sentinel { get; set; }
                public T Value { get; set; } = default!;
                public int GenericOnly { get; set; }
            }
            public sealed class GenericDerivedRow : GenericBaseRow<int> { public int Own { get; set; } }

            public sealed class JsonLiteIgnoreRow
            {
                public int Sentinel { get; set; }
                [JsonLiteIgnore] public int NoCondition { get; set; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.Always)] public int AlwaysCtor { get; set; }
                [JsonLiteIgnore(Condition = JsonLiteIgnoreCondition.Always)] public int AlwaysNamed { get; set; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.WhenWritingNull)] public string? NullCtor { get; set; }
                [JsonLiteIgnore(Condition = JsonLiteIgnoreCondition.WhenWritingNull)]
                public string? NullNamed { get; set; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.WhenWritingDefault)] public int DefaultCtor { get; set; }
                [JsonLiteIgnore(Condition = JsonLiteIgnoreCondition.WhenWritingDefault)]
                public int DefaultNamed { get; set; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.Never)] public int NeverCtor { get; set; }
                [JsonLiteIgnore(Condition = JsonLiteIgnoreCondition.Never)] public int NeverNamed { get; set; }
            }

            public sealed class StjIgnoreRow
            {
                public int Sentinel { get; set; }
                [JsonIgnore] public int NoCondition { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.Always)] public int AlwaysNamed { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NullNamed { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int DefaultNamed { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int NeverNamed { get; set; }
            }

            public sealed class WireIgnoreRow
            {
                public int Sentinel { get; set; }
                [WireIgnore] public int NoCondition { get; set; }
                [WireIgnore(Condition = WireIgnoreCondition.Always)] public int AlwaysNamed { get; set; }
                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)] public string? NullNamed { get; set; }
                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingDefault)] public int DefaultNamed { get; set; }
                [WireIgnore(Condition = WireIgnoreCondition.Never)] public int NeverNamed { get; set; }
            }

            public sealed class CustomIgnoreRow
            {
                public int Sentinel { get; set; }
                [Hide] public int NoCondition { get; set; }
                [Hide(Cond.Always)] public int AlwaysCtor { get; set; }
                [Hide(Condition = Cond.Always)] public int AlwaysNamed { get; set; }
                [Hide(Cond.WhenWritingNull)] public string? NullCtor { get; set; }
                [Hide(Condition = Cond.WhenWritingNull)] public string? NullNamed { get; set; }
                [Hide(Cond.Never)] public int NeverCtor { get; set; }
                [Hide(Condition = Cond.Never)] public int NeverNamed { get; set; }
                [Shade(Other.Maybe)] public int UnknownValue { get; set; }
                [Holder.NestedHide] public int Nested { get; set; }
            }

            public sealed class PrecedenceRow
            {
                public int Sentinel { get; set; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.Never)] [Hide] public int DefaultAheadKept { get; set; }
                [Hide(Cond.Never)] [WireIgnore] public int ConfiguredAheadOfWireKept { get; set; }
                [JsonIgnore] [Hide(Cond.Never)] public int StjAheadExcluded { get; set; }
                [Hide(Cond.Always)] [WireIgnore(Condition = WireIgnoreCondition.Never)]
                public int ConfiguredAlways { get; set; }
            }

            // The attributes are declared in the REVERSE of the name-list order (defaults, configured, WireIgnore): the
            // list decides, never the order a member declares them in.
            public sealed class ReverseOrderRow
            {
                public int Sentinel { get; set; }
                [WireIgnore] [Hide(Cond.Never)] public int ConfiguredBeforeWireKept { get; set; }
                [Hide(Cond.Never)] [JsonIgnore] public int StjBeforeConfiguredExcluded { get; set; }
                [Hide(Cond.Never)] [JsonLiteIgnore] public int LiteBeforeConfiguredExcluded { get; set; }
                [WireIgnore(Condition = WireIgnoreCondition.Never)] [Hide(Cond.Always)]
                public int ConfiguredAlwaysBeforeWireNeverExcluded { get; set; }
                [WireIgnore] [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
                public int StjNeverBeforeWireAlwaysKept { get; set; }
            }

            public sealed class UnsupportedRow
            {
                public int Sentinel { get; set; }
                public Action Callback { get; set; } = () => { };
            }
        }
        """;

    private static string Controller() =>
        "namespace Wire { [ApiController(\"rows\")] public sealed class RowsController {\n"
        + string.Concat(Rows.Select(r =>
            $"[Post(\"{r}\")] public Task<Outcome<int>> Go{r}({r} body) => throw new NotImplementedException();\n"))
        + "} }\n";

    private static BuildProperties Options(string? ignoreNames = ConfiguredIgnoreNames)
    {
        var values = new Dictionary<string, string> { ["build_property.JsonLiteNaming"] = "AsDeclared" };
        if (ignoreNames is not null) values["build_property.JsonLiteIgnoreAttributes"] = ignoreNames;
        return new BuildProperties(values);
    }

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("Seen", Header + source, GeneratorCompileHarness.PlatformReferences());

    private sealed record Oracle(CSharpCompilation Compilation, string Codec, ImmutableArray<string> Names);

    private static readonly Lazy<Oracle> Emitted = new(() =>
    {
        var compilation = Compile(Corpus + Controller());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()));
        var options = Options();
        var outcome = GeneratorCompileHarness.Run(compilation, options, new JsonCodecGenerator());
        return new Oracle(
            compilation,
            GeneratorCompileHarness.Flat(outcome.Text(JsonCodecGenerator.HintName)),
            JsonCodecGenerator.EffectiveIgnoreNames(options.GlobalOptions));
    });

    // The property names the writer method of Wire.<row> writes, or null when no such method is in the codec.
    private static string[]? Written(Oracle oracle, string row)
    {
        var signature = Regex.Match(oracle.Codec, @"void W_\w+\([^()]*?,\s*global::Wire\." + row + @" v\)");
        if (!signature.Success) return null;
        var start = signature.Index + signature.Length;
        var end = oracle.Codec.IndexOf(" private static ", start, StringComparison.Ordinal);
        var body = oracle.Codec[start..(end < 0 ? oracle.Codec.Length : end)];
        return [.. Regex.Matches(body, "WritePropertyName\\(\"(?<name>[^\"]*)\"\\)")
            .Select(m => m.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    // Members over the type and every base type declared in source: each base type is its own entry of the manifest,
    // and the codec writes a base member under the derived type.
    private static string[] Listed(Oracle oracle, string row)
    {
        var type = oracle.Compilation.GetTypeByMetadataName("Wire." + row)!;
        var listed = new SortedSet<string>(StringComparer.Ordinal);
        for (var t = type; t is not null && t.OriginalDefinition.DeclaringSyntaxReferences.Length > 0; t = t.BaseType)
            listed.UnionWith(SeenMembers.Members(t, oracle.Names));
        return [.. listed];
    }

    private static string[] OwnMembers(Oracle oracle, string metadataName) =>
        [.. SeenMembers.Members(oracle.Compilation.GetTypeByMetadataName(metadataName)!, oracle.Names)];

    [Fact(DisplayName = "CANARY: every corpus type has a writer in the emitted codec, and it writes its sentinel")]
    public void Canary_every_row_has_a_writer_with_its_sentinel()
    {
        var oracle = Emitted.Value;
        foreach (var row in Rows)
        {
            var written = Written(oracle, row);
            var codec = oracle.Codec[..Math.Min(3000, oracle.Codec.Length)];
            Assert.True(written is not null, $"no writer for Wire.{row} in: {codec}");
            Assert.Contains("Sentinel", written!);
        }
    }

    [Fact(DisplayName = "CONTAINMENT: every member the emitted codec writes is listed by the predicate")]
    public void Containment_every_written_member_is_listed()
    {
        var oracle = Emitted.Value;
        foreach (var row in Rows)
        {
            var missing = (Written(oracle, row) ?? []).Except(Listed(oracle, row)).ToArray();
            var names = string.Join(",", missing);
            Assert.True(missing.Length == 0, $"Wire.{row} writes {names}, which Members leaves out");
        }
    }

    [Fact(DisplayName = "EXACTNESS: what the predicate lists beyond the emitted codec is the row's pinned allowance")]
    public void Exactness_the_difference_is_the_pinned_allowance()
    {
        var oracle = Emitted.Value;
        foreach (var row in Rows)
        {
            var extra = Listed(oracle, row).Except(Written(oracle, row) ?? []).Order(StringComparer.Ordinal).ToArray();
            var allowed = Allowances.TryGetValue(row, out var names) ? names : [];
            Assert.True(
                extra.SequenceEqual(allowed),
                $"Wire.{row}: Members lists [{string.Join(",", extra)}] beyond the writer, "
                + $"allowance [{string.Join(",", allowed)}]");
        }
    }

    [Fact(DisplayName = "the key keeps the arity of a generic type and writes a nested type as Outer+Inner")]
    public void Key_keeps_arity_and_nesting()
    {
        var compilation = Compile(
            "namespace Wire { public class Payload<T> { } public class Outer { public class Inner { } } "
            + "public class Plain { } }");
        Type("Wire.Plain");
        Assert.Equal("Neemle.ApiLite.SeenMembers.v1:Wire.Plain", SeenMembers.Key(Type("Wire.Plain")));
        Assert.Equal("Neemle.ApiLite.SeenMembers.v1:Wire.Payload`1", SeenMembers.Key(Type("Wire.Payload`1")));
        Assert.Equal("Neemle.ApiLite.SeenMembers.v1:Wire.Outer+Inner", SeenMembers.Key(Type("Wire.Outer+Inner")));
        Assert.Equal("Neemle.ApiLite.SeenMembers.v1:#ignore", SeenMembers.IgnoreKey);

        INamedTypeSymbol Type(string name) => compilation.GetTypeByMetadataName(name)!;
    }

    [Fact(DisplayName = "Members lists the OWN declared members of a type definition, a base member at its base")]
    public void Members_are_the_own_declared_members_only()
    {
        var oracle = Emitted.Value;
        string[] Own(string name) => OwnMembers(oracle, name);

        Assert.Equal(["DerivedOnly", "Virt"], Own("Wire.DerivedRow"));
        Assert.Equal(["BaseOnly", "Sentinel", "Virt"], Own("Wire.BaseRow"));
        Assert.Equal(["GenericOnly", "Sentinel", "Value"], Own("Wire.GenericBaseRow`1"));
        Assert.Equal(["Own"], Own("Wire.GenericDerivedRow"));
        // A member that hides a base member is the derived type's own member, unless it is itself ignored Always.
        Assert.Equal(["BaseOnly"], Own("Wire.NewRow"));
        Assert.Empty(Own("Wire.NewIgnoredRow"));
    }

    [Fact(DisplayName = "the first NAME of the list that any attribute matches decides, not the first attribute")]
    public void The_name_list_order_is_the_precedence_not_the_declaration_order()
    {
        var oracle = Emitted.Value;

        Assert.Equal(
            ["ConfiguredBeforeWireKept", "Sentinel", "StjNeverBeforeWireAlwaysKept"],
            OwnMembers(oracle, "Wire.ReverseOrderRow"));
    }

    [Fact(DisplayName = "a member needs a public getter, an instance and no index parameter to be listed")]
    public void Members_need_a_public_getter()
    {
        var oracle = Emitted.Value;
        string[] Own(string name) => OwnMembers(oracle, name);

        Assert.Equal(["Sentinel"], Own("Wire.SetterOnlyRow"));
        Assert.Equal(["Sentinel"], Own("Wire.VisibilityRow"));
        Assert.Equal(["GetOnly", "InitOnly", "Req", "Sentinel", "Settable"], Own("Wire.PlainRow"));
        Assert.Equal(["A", "B", "Sentinel"], Own("Wire.RecordRow"));
    }

    private const string PeerSource = """
        namespace Wire
        {
            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAttribute : Attribute { }
            public partial class Body
            {
                public int Own { get; set; }
                [Hide] public int SourceHidden { get; set; }
            }
        }
        """;

    private static readonly PeerMember Hidden = new("Wire", "Body", "PeerHidden", Attribute: "[Wire.Hide]");

    private static readonly PeerMember Shown = new("Wire", "Body", "PeerShown");

    private static string[] BodyMembers(Compilation compilation, string? ignoreNames)
    {
        var names = JsonCodecGenerator.EffectiveIgnoreNames(Options(ignoreNames).GlobalOptions);
        return [.. SeenMembers.Members(compilation.GetTypeByMetadataName("Wire.Body")!, names)];
    }

    [Theory(DisplayName = "F2: a configured ignore attribute excludes a member a peer added, and one in source")]
    [InlineData(false)]
    [InlineData(true)]
    public void Configured_ignore_attribute_excludes_a_peer_added_member(bool materialized)
    {
        var compilation = Compile(PeerSource);
        // The peer double never reaches the ApiLite generator's input in the driver; the final compilation holds it.
        // The materializer double puts the same text in the input as an ordinary tree.
        Compilation final = materialized
            ? PeerTestDoubles.Materialize(PeerTestDoubles.Materialize(compilation, Hidden, "A.cs"), Shown, "B.cs")
            : PeerTestDoubles.Run(
                compilation, Options(), Hidden, "A.g.cs", new PeerTestDoubles.Generator(Shown, "B.g.cs")).Output;

        Assert.Equal(["Own", "PeerShown"], BodyMembers(final, "Wire.HideAttribute"));
        Assert.Equal(["Own", "PeerShown"], BodyMembers(final, "Wire.HideAttribute;Wire.Unrelated"));
        // Unconfigured, the same attribute decides nothing: the source member and the peer member are both listed.
        Assert.Equal(["Own", "PeerHidden", "PeerShown", "SourceHidden"], BodyMembers(final, null));
    }

    [Fact(DisplayName = "the peer generator double adds its member in the output compilation, under any hint name")]
    public void Peer_generator_double_is_a_true_peer()
    {
        var compilation = Compile(PeerSource);
        var outcome = PeerTestDoubles.Run(compilation, Options(), Hidden, "Any/Name.g.cs");

        Assert.Contains("PeerHidden", outcome.Text("Any/Name.g.cs"));
        Assert.DoesNotContain(
            compilation.SyntaxTrees, t => t.ToString().Contains("PeerHidden", StringComparison.Ordinal));
        Assert.Contains(outcome.Output.GetTypeByMetadataName("Wire.Body")!.GetMembers(), m => m.Name == "PeerHidden");
    }

    [Fact(DisplayName = "the effective ignore names are the emitter's defaults, the configured names, then WireIgnore")]
    public void Effective_ignore_names_follow_the_codec_order()
    {
        var configured = Options().GlobalOptions;
        var expected = JsonLiteEmitOptions.FromBuildProperties(configured).IgnoreAttributes
            .Add("Neemle.ApiLite.WireIgnoreAttribute");

        Assert.Equal([.. expected], [.. JsonCodecGenerator.EffectiveIgnoreNames(configured)]);
        Assert.Equal(
            [
                "Neemle.JsonLite.JsonLiteIgnoreAttribute", "System.Text.Json.Serialization.JsonIgnoreAttribute",
                "Wire.HideAttribute", "Wire.ShadeAttribute", "Wire.Holder+NestedHideAttribute",
                "Neemle.ApiLite.WireIgnoreAttribute",
            ],
            [.. JsonCodecGenerator.EffectiveIgnoreNames(configured)]);
        Assert.Equal(
            [
                "Neemle.JsonLite.JsonLiteIgnoreAttribute", "System.Text.Json.Serialization.JsonIgnoreAttribute",
                "Neemle.ApiLite.WireIgnoreAttribute",
            ],
            [.. JsonCodecGenerator.EffectiveIgnoreNames(Options(null).GlobalOptions)]);
    }

    [Fact(DisplayName = "the envelope helper matches a configured NESTED attribute by its metadata name (Outer+Inner)")]
    public void Envelope_ignoring_matches_a_nested_attribute_by_metadata_name()
    {
        var compilation = Compile("""
            namespace Wire
            {
                public static class Holder { public sealed class NestedHideAttribute : Attribute { } }
                public sealed class Probe { [Holder.NestedHide] public int Value { get; init; } }
            }
            """);
        var property = compilation.GetTypeByMetadataName("Wire.Probe")!
            .GetMembers("Value").OfType<IPropertySymbol>().Single();

        Assert.Equal((true, false), McpEnvelopeSchema.Ignoring(property, ["Wire.Holder+NestedHideAttribute"]));
        Assert.Equal((false, false), McpEnvelopeSchema.Ignoring(property, ["Wire.Holder.NestedHideAttribute"]));
    }

    private const string Envelope = """
        namespace Wire
        {
            [McpEnvelope]
            public sealed class Env
            {
                public int Kept { get; init; }
                [JsonLiteIgnore] public int LiteSkipped { get; init; }
                [JsonIgnore] public int StjSkipped { get; init; }
                [WireIgnore] public int WireSkipped { get; init; }
                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)] public string? WireOptional { get; init; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int StjOptional { get; init; }
                [JsonLiteIgnore(JsonLiteIgnoreCondition.Never)] [WireIgnore] public int LiteNeverWins { get; init; }
                [Hide] public int Configured { get; init; }
            }
            [AttributeUsage(AttributeTargets.Property)] public sealed class HideAttribute : Attribute { }
        }
        """;

    // The schema this envelope published before the overload existed (taken with the same fixture at the parent
    // commit): the three built-in ignore attributes decide, [Hide] is no ignore attribute to it.
    private const string ExpectedEnvelopeSchema =
        "\"type\":\"object\",\"required\":[\"kept\",\"liteNeverWins\",\"configured\"],\"properties\":{"
        + "\"kept\":{\"type\":\"integer\"},\"wireOptional\":{\"type\":[\"string\",\"null\"]},"
        + "\"stjOptional\":{\"type\":\"integer\"},\"liteNeverWins\":{\"type\":\"integer\"},"
        + "\"configured\":{\"type\":\"integer\"}}";

    private static (string Schema, IPropertySymbol Configured) BuildEnvelope()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SeenEnvelope", Header + Envelope, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()));
        var envelope = compilation.GetTypeByMetadataName("Wire.Env")!;
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, envelope, out var error);
        Assert.Equal("", error);
        return (schema!, envelope.GetMembers("Configured").OfType<IPropertySymbol>().Single());
    }

    [Fact(DisplayName = "the envelope schema is byte-identical: the default ignore names are the three it always read")]
    public void Envelope_default_ignore_names_publish_the_same_schema()
    {
        Assert.Equal(ExpectedEnvelopeSchema, BuildEnvelope().Schema);
    }

    [Fact(DisplayName = "the envelope helper takes the name list: a configured attribute decides")]
    public void Envelope_ignoring_overload_takes_the_name_list()
    {
        var (_, configured) = BuildEnvelope();
        ImmutableArray<string> defaults =
        [
            "Neemle.JsonLite.JsonLiteIgnoreAttribute", "System.Text.Json.Serialization.JsonIgnoreAttribute",
            "Neemle.ApiLite.WireIgnoreAttribute",
        ];

        Assert.Equal((false, false), McpEnvelopeSchema.Ignoring(configured, defaults));
        Assert.Equal((true, false), McpEnvelopeSchema.Ignoring(configured, defaults.Add("Wire.HideAttribute")));
    }
}
