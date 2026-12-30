using System.Collections.Immutable;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// PeerAddedMemberAnalyzer (APIL-52, APILITE031) diffs the final symbols of each type the manifest names against the
// manifest SeenMembersGenerator writes (APIL-57), with SeenMembers.Members (pinned in SeenMembersPredicateTests) and
// the ignore names the manifest carries. Every row runs the analyzer through Compilation.WithAnalyzers over the output
// of a generator driver that holds the real SeenMembersGenerator and the peer doubles of PeerTestDoubles, so the
// member a peer adds is a member of the final compilation and of no compilation a generator was given. A row that
// says "no report" also reads the manifest, so it cannot pass by finding no manifest. The malformed-manifest rows are
// hand-written assembly metadata: an analyzer that threw would be reported by the runner as AD0001, which every row
// refuses.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerTests
{
    private const string Id = "APILITE031";
    internal const string Prefix = SeenMembers.Prefix;

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    // Body is a REST body used by two actions; Inner is a property type and Payload<Guid> a closed generic property
    // type of it (the manifest names the open definition Payload`1); Stranger is read by no artifact.
    private const string Rest = """
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();

                [Post("again")]
                public Task<Outcome<int>> Again(Body body) => throw new NotImplementedException();
            }

            public partial class Body
            {
                public string? Name { get; set; }
                public Inner Nested { get; set; } = new();
                public Payload<Guid> Wrapped { get; set; } = new();
            }

            public partial class Inner { public int Z { get; set; } }

            public partial class Payload<T> { public T? Value { get; set; } }

            public partial class Stranger { public int S { get; set; } }
        }
        """;

    // An [McpTool] shape: Pick is the positional record the tool binds its arguments to; it is no REST body.
    private const string Mcp = """
        namespace Wire
        {
            public sealed record Row(int A);

            public sealed partial record Pick(string Name, int? Size);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<Row>> Make(Pick pick, [CurrentUser] Guid caller) =>
                    throw new NotImplementedException();
            }
        }
        """;

    // A type the codec reads only because a configured root attribute says so: no controller, no tool.
    private const string Configured = """
        namespace Wire
        {
            [Root]
            public sealed partial class Cfg { public int A { get; set; } }
        }
        """;

    // Two configured ignore attributes: Hide skips a member when its Condition is Always (7 here, not the first enum
    // value), Shade carries the condition as a constructor argument. Root marks a configured root.
    internal const string Attributes = """
        namespace Wire
        {
            public enum Cond { Never = 0, Always = 7, WhenWritingNull = 8 }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAttribute : Attribute
            {
                public HideAttribute() { }
                public HideAttribute(Cond condition) => Condition = condition;
                public Cond Condition { get; set; } = Cond.Always;
            }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class ShadeAttribute(Cond condition) : Attribute
            {
                public Cond Condition { get; } = condition;
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class RootAttribute : Attribute { }
        }
        """;

    // A type for the rows that write the manifest by hand: no controller needed, the manifest names it.
    internal const string Plain = """
        namespace Wire
        {
            public partial class Body
            {
                public int Id { get; set; }
                public int Extra { get; set; }
            }
        }
        """;

    private static readonly PeerMember Extra = new("Wire", "Body", "Extra");

    private static BuildProperties Props(params (string Key, string Value)[] values) =>
        new(values.ToDictionary(v => "build_property." + v.Key, v => v.Value, StringComparer.Ordinal));

    // Assembly attributes written by hand come before the first declaration.
    internal static CSharpCompilation Manual(string assemblyAttributes, params string[] parts) =>
        Manual(null, assemblyAttributes, parts);

    internal static CSharpCompilation Manual(
        GeneratorCompileHarness.Uncompilable? doesNotCompile, string assemblyAttributes, params string[] parts) =>
        GeneratorCompileHarness.Compile(
            "Analyzed",
            [GeneratorCompileHarness.Parse(Header + assemblyAttributes + string.Concat(parts))],
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: doesNotCompile);

    private static CSharpCompilation Build(params string[] parts) => Manual("", parts);

    private static Compilation Errorless(Compilation output)
    {
        Assert.Empty(output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id + ": " + d.GetMessage()));
        return output;
    }

    // The output of one driver run over the real manifest generator and the given doubles, which must not fail.
    private static Compilation Driven(
        CSharpCompilation compilation, BuildProperties properties, params IIncrementalGenerator[] generators)
    {
        var outcome = GeneratorCompileHarness.Run(compilation, properties, generators);
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        return Errorless(outcome.Output);
    }

    private static Compilation Peered(
        CSharpCompilation compilation, BuildProperties properties, PeerMember member,
        string hintName = PeerTestDoubles.DefaultHintName, params IIncrementalGenerator[] more) =>
        Errorless(PeerTestDoubles.Run(compilation, properties, member, hintName, [new SeenMembersGenerator(), .. more])
            .Output);

    internal static Diagnostic[] Reports(Compilation output, bool reportSuppressed = false)
    {
        var all = PeerTestDoubles.Analyze(output, reportSuppressed, new PeerAddedMemberAnalyzer());
        Assert.DoesNotContain(all, d => d.Id != Id);
        return [.. all];
    }

    // The list the manifest of the output carries for a type, null when the manifest has no entry for it.
    internal static string? Seen(Compilation output, string type)
    {
        foreach (var attribute in output.Assembly.GetAttributes())
            if (attribute.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                && (string?)attribute.ConstructorArguments[0].Value == Prefix + type)
                return (string?)attribute.ConstructorArguments[1].Value;
        return null;
    }

    private static string At(Diagnostic report) =>
        report.Location.SourceTree!.GetText().ToString(report.Location.SourceSpan);

    private const string Generator = "Neemle.ApiLite.Generator";

    private static string AnalyzerSource() =>
        File.ReadAllText(LibraryTree.Path("src", Generator, "PeerAddedMemberAnalyzer.cs"));

    // One manifest entry the generator would write, as source text.
    internal static string Entry(string key, string value) =>
        $"[assembly: AssemblyMetadata(\"{Prefix}{key}\", \"{value}\")]\n";

    public static TheoryData<string> HintNames => new()
    {
        "Peer.g.cs", "anything", "deep/er/path/Whatever.Generated.cs", "Body.g.cs", "Wire.Body.Extra.cs",
    };

    [Fact(DisplayName = "APILITE031 is one Warning in category ApiLite, enabled by default, with no help link")]
    public void The_descriptor_is_declared_once()
    {
        var descriptors = typeof(PeerAddedMemberAnalyzer)
            .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
            .ToArray();
        var field = Assert.Single(descriptors);
        Assert.True(field.IsInitOnly && !field.IsPublic);
        var descriptor = (DiagnosticDescriptor)field.GetValue(null)!;
        Assert.Equal(Id, descriptor.Id);
        Assert.Equal("ApiLite", descriptor.Category);
        Assert.Equal(DiagnosticSeverity.Warning, descriptor.DefaultSeverity);
        Assert.True(descriptor.IsEnabledByDefault);
        Assert.Equal("", descriptor.HelpLinkUri);
        Assert.Same(descriptor, Assert.Single(new PeerAddedMemberAnalyzer().SupportedDiagnostics));
    }

    [Fact(DisplayName = "AnalyzerReleases.Unshipped.md carries one APILITE031 row, and the analyzer runs concurrently")]
    public void The_release_row_and_concurrency_are_declared()
    {
        var rows = File.ReadAllLines(LibraryTree.Path("src", Generator, "AnalyzerReleases.Unshipped.md"))
            .Where(l => l.StartsWith(Id + " |", StringComparison.Ordinal))
            .ToArray();
        var row = Assert.Single(rows);
        Assert.StartsWith(Id + " | ApiLite | Warning | ", row, StringComparison.Ordinal);
        Assert.True(row.Length > (Id + " | ApiLite | Warning | ").Length + 20);

        Assert.Contains("EnableConcurrentExecution()", AnalyzerSource(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a member written in a source file is no report")]
    public void A_source_member_is_not_reported()
    {
        var output = Driven(Build(Rest), BuildProperties.None, new SeenMembersGenerator());

        Assert.Equal("Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "a member a peer wrote into a source file before the compiler is no report")]
    public void A_materialized_member_is_not_reported()
    {
        var materialized = PeerTestDoubles.Materialize(Build(Rest), Extra);
        var output = Driven(materialized, BuildProperties.None, new SeenMembersGenerator());

        Assert.Equal("Extra,Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Theory(DisplayName = "a member a peer generator adds in the same driver is reported, whatever the hint name")]
    [MemberData(nameof(HintNames))]
    public void A_generator_added_member_is_reported(string hintName)
    {
        var compilation = Build(Rest);
        var output = Peered(compilation, BuildProperties.None, Extra, hintName);

        Assert.Equal("Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        var report = Assert.Single(Reports(output));
        Assert.Equal(DiagnosticSeverity.Warning, report.Severity);
        Assert.Equal("Body", At(report));
        Assert.Same(output.SyntaxTrees.First(), report.Location.SourceTree);
        Assert.NotSame(output.SyntaxTrees.Last(), report.Location.SourceTree);
        var message = report.GetMessage();
        Assert.Contains("Wire.Body", message);
        Assert.Contains("property Extra", message);
        Assert.Contains("JSON codec", message);
        Assert.Contains("OpenAPI", message);
        Assert.Contains("MCP", message);
        Assert.Contains("validator", message);
        Assert.Contains("peer", message);
    }

    [Theory(DisplayName = "an MCP shape, a nested type, an open generic and a configured-only root are diffed")]
    [InlineData("Rest", "Inner", "class", "Wire.Inner", "Inner")]
    [InlineData("Rest", "Payload<T>", "class", "Wire.Payload<T>", "Payload")]
    [InlineData("Mcp", "Pick", "record", "Wire.Pick", "Pick")]
    [InlineData("Configured", "Cfg", "class", "Wire.Cfg", "Cfg")]
    public void Every_kind_of_type_the_artifacts_read_is_diffed(
        string source, string type, string kind, string display, string written)
    {
        var text = source switch { "Rest" => Rest, "Mcp" => Mcp, _ => Configured };
        var properties = source == "Configured"
            ? Props(("JsonLiteRootAttributes", "Wire.RootAttribute"))
            : BuildProperties.None;
        var output = Peered(Build(Attributes, text), properties, new PeerMember("Wire", type, "Extra", Kind: kind));

        var report = Assert.Single(Reports(output));
        Assert.Equal(written, At(report));
        Assert.Contains(display + " has public property Extra", report.GetMessage());
    }

    [Fact(DisplayName = "a row with ApiLiteJson=stj is reported once, and the message names neither JSON path")]
    public void The_stj_path_is_reported_too()
    {
        var output = Peered(Build(Rest), Props(("ApiLiteJson", "stj")), Extra);

        var report = Assert.Single(Reports(output));
        var message = report.GetMessage();
        Assert.Contains("Wire.Body has public property Extra", message);
        foreach (var path in new[] { "stj", "jsonlite", "System.Text.Json" })
            Assert.DoesNotContain(path, message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "one report per type however many actions use it and members were added, naming all")]
    public void One_report_names_every_added_member_of_a_type()
    {
        var more = new PeerMember("Wire", "Body", "More");
        var output = Peered(
            Build(Rest), BuildProperties.None, Extra, "A.g.cs", new PeerTestDoubles.Generator(more, "B.g.cs"));

        Assert.Equal("Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        var report = Assert.Single(Reports(output));
        Assert.Contains("Wire.Body has public properties Extra, More", report.GetMessage());
    }

    [Fact(DisplayName = "two types each get their own report")]
    public void Each_type_has_its_own_report()
    {
        var output = Peered(
            Build(Rest), BuildProperties.None, Extra, "A.g.cs",
            new PeerTestDoubles.Generator(new PeerMember("Wire", "Inner", "Deep"), "B.g.cs"));

        Assert.Equal(["Body", "Inner"], Reports(output).Select(At).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the report is at the first declaration of a type split over the source and a generated tree")]
    public void The_report_is_at_the_source_declaration_of_a_two_location_partial()
    {
        var output = Peered(Build(Rest), BuildProperties.None, Extra);

        var body = output.GetTypeByMetadataName("Wire.Body")!;
        Assert.Equal(2, body.DeclaringSyntaxReferences.Length);
        var report = Assert.Single(Reports(output));
        var source = output.SyntaxTrees.First();
        Assert.Same(source, report.Location.SourceTree);
        Assert.Equal(source.GetText().ToString().IndexOf("public partial class Body", StringComparison.Ordinal) + 21,
            report.Location.SourceSpan.Start);
        var peer = Assert.Single(output.SyntaxTrees, t => Path.GetFileName(t.FilePath) == "Peer.g.cs");
        Assert.Contains(body.DeclaringSyntaxReferences, r => r.SyntaxTree == peer);
        Assert.NotSame(source, peer);
    }

    [Fact(DisplayName = "of two source parts the report is at the first, in tree order and then in text order")]
    public void The_first_declaration_is_chosen_by_tree_order_then_position()
    {
        var main = GeneratorCompileHarness.Parse(
            Header + Rest + "namespace Wire { public partial class Body { } }", path: "z.cs");
        var other = GeneratorCompileHarness.Parse(
            Header + "namespace Wire { public partial class Body { public int Local { get; set; } } }", path: "a.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "Parts", [main, other], GeneratorCompileHarness.PlatformReferences());
        var output = Peered(compilation, BuildProperties.None, Extra);

        Assert.Equal("Local,Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        var report = Assert.Single(Reports(output));
        var first = output.SyntaxTrees.First(t => t.FilePath == "z.cs");
        Assert.Same(first, report.Location.SourceTree);
        var text = first.GetText().ToString();
        var start = text.IndexOf("public partial class Body\n", StringComparison.Ordinal) + 21;
        Assert.Equal(start, report.Location.SourceSpan.Start);
    }

    [Fact(DisplayName = "a type whose every declaration is in a generated-named file is still reported, there")]
    public void A_type_declared_only_in_generated_named_files_is_reported()
    {
        var tree = GeneratorCompileHarness.Parse(Header + Rest, path: "obj/Rest.g.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "Generated", [tree], GeneratorCompileHarness.PlatformReferences());
        var output = Peered(compilation, BuildProperties.None, Extra);

        var report = Assert.Single(Reports(output));
        Assert.Equal("obj/Rest.g.cs", report.Location.SourceTree!.FilePath);
    }

    [Fact(DisplayName = "#pragma warning disable APILITE031 at the declaration suppresses that type's report only")]
    public void A_pragma_at_the_declaration_suppresses_the_report()
    {
        var silenced = Rest.Replace(
            "    public partial class Body", "#pragma warning disable APILITE031\n    public partial class Body");
        Assert.NotEqual(Rest, silenced);
        var output = Peered(
            Build(silenced), BuildProperties.None, Extra, "A.g.cs",
            new PeerTestDoubles.Generator(new PeerMember("Wire", "Inner", "Deep"), "B.g.cs"));

        // The pragma is above Body and stays on for the rest of the file: Inner, declared below it, is covered too.
        Assert.Empty(Reports(output));
        var all = Reports(output, reportSuppressed: true);
        Assert.Equal(2, all.Length);
        Assert.All(all, d => Assert.True(d.IsSuppressed));

        var scoped = Rest.Replace(
            "    public partial class Body", "#pragma warning disable APILITE031\n    public partial class Body")
            .Replace(
                "    public partial class Inner",
                "#pragma warning restore APILITE031\n    public partial class Inner");
        var partly = Peered(
            Build(scoped), BuildProperties.None, Extra, "A.g.cs",
            new PeerTestDoubles.Generator(new PeerMember("Wire", "Inner", "Deep"), "B.g.cs"));
        Assert.Equal("Inner", At(Assert.Single(Reports(partly))));
    }

    [Fact(DisplayName = "no manifest, no report: a peer member is invisible to an analyzer that has nothing to diff")]
    public void An_absent_manifest_is_silent()
    {
        var withoutManifest = PeerTestDoubles.Run(Build(Rest), BuildProperties.None, Extra).Output;
        Assert.Null(Seen(withoutManifest, "Wire.Body"));
        Assert.Empty(Reports(Errorless(withoutManifest)));

        Assert.Single(Reports(Peered(Build(Rest), BuildProperties.None, Extra)));
    }

    [Fact(DisplayName = "the manifest's #ignore names are honoured: a configured attribute hides a peer member")]
    public void A_configured_ignore_attribute_excludes_a_peer_added_member()
    {
        var configured = Props(("JsonLiteIgnoreAttributes", "Wire.HideAttribute"));

        Assert.Empty(Reports(Peered(Build(Attributes, Rest), configured, Extra with { Attribute = "[Wire.Hide]" })));
        Assert.Single(Reports(Peered(Build(Attributes, Rest), configured, Extra)));
        // The same attribute is no ignore marker where the build property does not name it.
        Assert.Single(Reports(Peered(
            Build(Attributes, Rest), BuildProperties.None, Extra with { Attribute = "[Wire.Hide]" })));
    }

    [Theory(DisplayName = "a peer member ignored Always, by a fixed or a configured attribute, is excluded")]
    [InlineData("[Neemle.ApiLite.WireIgnore]", 0)]
    [InlineData("[System.Text.Json.Serialization.JsonIgnore]", 0)]
    [InlineData("[Wire.Hide]", 0)]
    [InlineData("[Wire.Hide(Wire.Cond.Always)]", 0)]
    [InlineData("[Wire.Shade(Wire.Cond.Always)]", 0)]
    [InlineData("[Wire.Hide(Wire.Cond.WhenWritingNull)]", 1)]
    [InlineData("[Wire.Hide(Wire.Cond.Never)]", 1)]
    [InlineData("[Wire.Shade(Wire.Cond.Never)]", 1)]
    [InlineData("[System.Obsolete]", 1)]
    public void The_ignore_condition_decides(string attribute, int reports)
    {
        var properties = Props(("JsonLiteIgnoreAttributes", "Wire.HideAttribute;Wire.ShadeAttribute"));
        var output = Peered(Build(Attributes, Rest), properties, Extra with { Attribute = attribute });

        Assert.Equal(reports, Reports(output).Length);
    }

    [Fact(DisplayName = "a configured-only root is diffed; a type no artifact reads is not")]
    public void A_configured_only_root_is_diffed_and_a_stranger_is_not()
    {
        var properties = Props(("JsonLiteRootAttributes", "Wire.RootAttribute"));
        var cfg = new PeerMember("Wire", "Cfg", "Extra");
        var source = Build(Attributes, Configured, Rest);

        var output = Peered(source, properties, cfg);
        Assert.Equal("A", Seen(output, "Wire.Cfg"));
        Assert.Equal("Cfg", At(Assert.Single(Reports(output))));

        var stranger = Peered(source, properties, new PeerMember("Wire", "Stranger", "Extra"));
        Assert.Null(Seen(stranger, "Wire.Stranger"));
        Assert.Empty(Reports(stranger));

        // Without the property naming the root attribute the type is not a root, has no entry, and is not diffed.
        var plain = Peered(source, BuildProperties.None, cfg);
        Assert.Null(Seen(plain, "Wire.Cfg"));
        Assert.Empty(Reports(plain));
    }

    // C# 12 (the language of this toolchain) has no partial property, so no peer can put an attribute on an existing
    // property; the attribute a peer can add is one on the type. Either way no property name is added.
    [Fact(DisplayName = "limit: a peer that adds only an attribute adds no name and is not reported")]
    public void An_attribute_only_peer_is_not_reported()
    {
        var attribute = new PeerTestDoubles.TextGenerator(
            "namespace Wire { [System.Obsolete] partial class Body { } }");
        var output = Driven(Build(Attributes, Rest), BuildProperties.None, new SeenMembersGenerator(), attribute);

        Assert.Contains(output.GetTypeByMetadataName("Wire.Body")!.GetAttributes(),
            a => a.AttributeClass?.Name == "ObsoleteAttribute");
        Assert.Equal("Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "limit: a peer that adds only a constructor adds no name and is not reported")]
    public void A_constructor_only_peer_is_not_reported()
    {
        var constructors = new PeerTestDoubles.TextGenerator(
            "namespace Wire { partial class Body { public Body() { } public Body(int seed) { } } }");
        var output = Driven(Build(Rest), BuildProperties.None, new SeenMembersGenerator(), constructors);

        Assert.Equal(2, output.GetTypeByMetadataName("Wire.Body")!.Constructors
            .Count(c => !c.IsStatic && c.DeclaredAccessibility == Accessibility.Public));
        Assert.Empty(Reports(output));
    }

    private static readonly GeneratorCompileHarness.Uncompilable WrittenByPeer = new(
        "the input names a type that only a peer generator writes",
        "CS0246 The type or namespace name 'Whole' could not be found",
        "CS0103 The name 'PeerConstants' does not exist");

    [Fact(DisplayName = "limit: a type a peer defines as a whole is in no manifest and is not reported")]
    public void A_type_wholly_defined_by_a_peer_is_not_reported()
    {
        var held = Rest.Replace(
            "public string? Name { get; set; }",
            "public string? Name { get; set; }\n        public Whole Held { get; set; } = new();");
        var whole = new PeerTestDoubles.TextGenerator(
            "namespace Wire { public class Whole { public int W { get; set; } } }");
        var output = Driven(
            Manual(WrittenByPeer, "", held), BuildProperties.None, new SeenMembersGenerator(), whole);

        Assert.Null(Seen(output, "Wire.Whole"));
        Assert.Equal("Held,Name,Nested,Wrapped", Seen(output, "Wire.Body"));
        Assert.Contains("W", output.GetTypeByMetadataName("Wire.Whole")!.GetMembers().Select(m => m.Name));
        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "a member whose ignore condition only a peer constant resolves is listed (kept) and not "
                        + "reported")]
    public void An_unresolved_condition_in_the_input_keeps_the_member()
    {
        var body = Rest.Replace(
            "public string? Name { get; set; }",
            "public string? Name { get; set; }\n"
            + "        [Hide(Condition = PeerConstants.Mode)] public int Late { get; set; }");
        var constants = new PeerTestDoubles.TextGenerator(
            "namespace Wire { public static class PeerConstants { public const Cond Mode = Cond.Never; } }");
        var output = Driven(
            Manual(WrittenByPeer, "", Attributes, body), Props(("JsonLiteIgnoreAttributes", "Wire.HideAttribute")),
            new SeenMembersGenerator(), constants);

        // An unresolved Condition is JSONLITE004 and keeps the member (json.lite 0.1.1), so it is listed and the
        // constant the peer adds (Never) agrees: nothing is missing from the manifest.
        Assert.Contains("Late", Seen(output, "Wire.Body")!.Split(','));
        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "the analyzer source and the inputs of the peer rows name nothing outside Neemle.ApiLite")]
    public void Nothing_outside_ApiLite_is_named()
    {
        var source = AnalyzerSource();
        var inputs = new[] { Rest, Mcp, Configured, Attributes, Plain, Extra.Text() };
        string[] products =
            ["JsonLite", "json.lite", "OrmLite", "orm.lite", "Newtonsoft", "Npgsql", "Tskr", "Neemle.Orm"];

        foreach (var text in inputs.Append(source))
        {
            Assert.DoesNotMatch(new Regex(@"Neemle\.(?!ApiLite\b)"), text);
            foreach (var product in products) Assert.DoesNotContain(product, text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
