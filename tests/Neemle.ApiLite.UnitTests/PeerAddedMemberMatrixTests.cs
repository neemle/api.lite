using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The no-false-positive and surface matrix of APILITE031 (APIL-43): each row builds a compilation, runs the real
// SeenMembersGenerator and the peer doubles of PeerTestDoubles in ONE driver, and runs PeerAddedMemberAnalyzer over the
// output with Compilation.WithAnalyzers, as the compiler does. A row that says "no report" also reads the manifest, so
// it cannot pass by finding no manifest, and each family has a control row that reports, so a silent row cannot be a
// peer that never added anything.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberMatrixTests
{
    private const string Id = "APILITE031";
    private const string SourcePath = "/proj/Rows.cs";

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    // Body is used by two actions; Inner is a property type of it; Stranger is read by no artifact.
    private const string Rows = """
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
                public int Id { get; set; }
                public Inner Nested { get; set; } = new();
            }

            public partial class Inner { public int Z { get; set; } }

            public partial class Stranger { public int S { get; set; } }
        }
        """;

    // Slot, Who and Token are the types of a route, a [CurrentUser] and a [CurrentPat] parameter: no body, no artifact.
    private const string NotBodies = """
        namespace Wire
        {
            public sealed partial record Slot(string Id);
            public sealed partial record Who(string Name);
            public sealed partial record Token(string Id);

            [ApiController("not")]
            public sealed class NotController
            {
                [Get("{slot}/route")]
                public Task<Outcome<int>> Route(Slot slot) => throw new NotImplementedException();

                [Get("query")]
                public Task<Outcome<int>> Kinds(string? s, int i, Guid g) => throw new NotImplementedException();

                [Get("user")]
                public Task<Outcome<int>> User([CurrentUser] Who who) => throw new NotImplementedException();

                [Get("pat")]
                public Task<Outcome<int>> Pat([CurrentPat] Token pat) => throw new NotImplementedException();

                [Get("ctx")]
                public Task<Outcome<int>> Ctx(Microsoft.AspNetCore.Http.HttpContext ctx)
                    => throw new NotImplementedException();

                [Post("body")]
                public Task<Outcome<int>> Whole(Body body) => throw new NotImplementedException();
            }

            public partial class Body { public int Id { get; set; } }
        }
        """;

    private const string Foreign = "namespace Lib { public class Dto { public int A { get; set; } } }";

    private const string ForeignUse = """
        namespace Wire
        {
            [ApiController("foreign")]
            public sealed class ForeignController
            {
                [Post("dto")]
                public Task<Outcome<int>> Go(Lib.Dto dto) => throw new NotImplementedException();

                [Post("own")]
                public Task<Outcome<int>> Own(Body body) => throw new NotImplementedException();
            }

            public partial class Body { public int Id { get; set; } }
        }
        """;

    private const string Surfaces = """
        namespace Wire
        {
            [ApiController("surf")]
            public sealed class SurfController
            {
                [Post("root")]
                public Task<Outcome<int>> Go(Root body) => throw new NotImplementedException();

                [Post("pinned")]
                public Task<Outcome<int>> Pin(Pinned? pinned) => throw new NotImplementedException();
            }

            public partial class Basis { public int B { get; set; } }

            public sealed partial class Root : Basis
            {
                public List<Elem>? Many { get; set; }
                public Dictionary<string, Val>? Map { get; set; }
                public Slab Flat { get; set; }
            }

            public partial class Elem { public int E { get; set; } }
            public partial class Val { public int V { get; set; } }
            public partial record struct Slab(int N);
            public partial record struct Pinned(int P);
        }
        """;

    private const string Cfg = """
        namespace Wire
        {
            [Root]
            public sealed partial class Cfg { public int A { get; set; } }
        }
        """;

    private static readonly PeerMember Extra = new("Wire", "Body", "Extra");

    private static BuildProperties Props(params (string Key, string Value)[] values) =>
        new(values.ToDictionary(v => "build_property." + v.Key, v => v.Value, StringComparer.Ordinal));

    private static CSharpCompilation Build(
        IEnumerable<MetadataReference>? more = null, params string[] parts) =>
        GeneratorCompileHarness.Compile(
            "Matrix",
            [GeneratorCompileHarness.Parse(Header + string.Concat(parts), path: SourcePath)],
            [.. GeneratorCompileHarness.PlatformReferences(), .. more ?? []]);

    private static CSharpCompilation Build(params string[] parts) => Build(null, parts);

    private static IIncrementalGenerator Adds(PeerMember member, string hint = "Peer.g.cs") =>
        new PeerTestDoubles.Generator(member, hint);

    private static IIncrementalGenerator Text(string source, string hint = "Peer.g.cs") =>
        new PeerTestDoubles.TextGenerator(source, hint);

    // The output of one driver over the real manifest generator and the given peers; it must not fail or hold an error.
    private static Compilation Drive(
        CSharpCompilation compilation, BuildProperties properties, params IIncrementalGenerator[] peers)
    {
        var outcome = GeneratorCompileHarness.Run(compilation, properties, [new SeenMembersGenerator(), .. peers]);
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id + ": " + d.GetMessage()));
        return outcome.Output;
    }

    private static string At(Diagnostic report) =>
        report.Location.SourceTree!.GetText().ToString(report.Location.SourceSpan);

    private static string Seen(Compilation output, string type) =>
        PeerAddedMemberAnalyzerTests.Seen(output, type) ?? "<no entry>";

    private static Diagnostic[] Reports(Compilation output) => PeerAddedMemberAnalyzerTests.Reports(output);

    private static string Members(Compilation output, string type) =>
        string.Join(",", output.GetTypeByMetadataName(type)!.GetMembers().Select(m => m.Name));

    [Fact(DisplayName = "no report: a body declared whole in source, with no peer, and one a peer materialized first")]
    public void A_declared_body_and_a_materialized_peer_are_silent()
    {
        var plain = Drive(Build(Rows), BuildProperties.None);
        Assert.Equal("Id,Name,Nested", Seen(plain, "Wire.Body"));
        Assert.Empty(Reports(plain));

        var materialized = Drive(PeerTestDoubles.Materialize(Build(Rows), Extra), BuildProperties.None);
        Assert.Equal("Extra,Id,Name,Nested", Seen(materialized, "Wire.Body"));
        Assert.Empty(Reports(materialized));
    }

    [Fact(DisplayName = "control: the same body with a public property a peer generator adds is reported")]
    public void A_public_property_added_by_a_generator_is_the_control()
    {
        var output = Drive(Build(Rows), BuildProperties.None, Adds(Extra));

        Assert.Equal("Id,Name,Nested", Seen(output, "Wire.Body"));
        var report = Assert.Single(Reports(output));
        Assert.Equal("Body", At(report));
        Assert.Contains("Wire.Body has public property Extra", report.GetMessage());
    }

    [Theory(DisplayName = "no report: a peer adds a member that is no listed property")]
    [InlineData("private int P { get; set; }", "P")]
    [InlineData("internal int I { get; set; }", "I")]
    [InlineData("protected int Q { get; set; }", "Q")]
    [InlineData("private protected int R { get; set; }", "R")]
    [InlineData("public static int S { get; set; }", "S")]
    [InlineData("public int F;", "F")]
    [InlineData("public static int SF;", "SF")]
    [InlineData("public int M() => 0;", "M")]
    [InlineData("public static int SM() => 0;", "SM")]
    [InlineData("public int this[int i] => i;", "this[]")]
    [InlineData("public int WriteOnly { set { } }", "WriteOnly")]
    public void A_member_that_is_not_a_public_instance_property_is_silent(string member, string name)
    {
        var output = Drive(
            Build(Rows), BuildProperties.None, Text($"namespace Wire {{ partial class Body {{ {member} }} }}"));

        Assert.Equal("Id,Name,Nested", Seen(output, "Wire.Body"));
        Assert.Contains(name, output.GetTypeByMetadataName("Wire.Body")!.GetMembers().Select(m => m.Name));
        Assert.Empty(Reports(output));
    }

    [Theory(DisplayName = "no report: a peer adds a property that an ignore attribute skips, built in or configured")]
    [InlineData("[System.Text.Json.Serialization.JsonIgnore]")]
    [InlineData("[Neemle.ApiLite.WireIgnore(Condition = Neemle.ApiLite.WireIgnoreCondition.Always)]")]
    [InlineData("[Wire.Hide]")]
    [InlineData("[Wire.Shade(Wire.Cond.Always)]")]
    public void A_peer_property_that_is_ignored_is_silent(string attribute)
    {
        var properties = Props(("JsonLiteIgnoreAttributes", "Wire.HideAttribute;Wire.ShadeAttribute"));
        var output = Drive(
            Build(PeerAddedMemberAnalyzerTests.Attributes, Rows), properties,
            Adds(Extra with { Attribute = attribute }));

        Assert.Equal("Id,Name,Nested", Seen(output, "Wire.Body"));
        Assert.Contains("Extra", Members(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Theory(DisplayName = "no report: a peer that adds only an attribute or only a constructor adds no property name")]
    [InlineData("namespace Wire { [System.Obsolete] partial class Body { } }")]
    [InlineData("namespace Wire { partial class Body { public Body() { } public Body(int seed) { } } }")]
    public void A_peer_that_adds_no_property_is_silent(string source)
    {
        var output = Drive(Build(Rows), BuildProperties.None, Text(source));

        Assert.Equal("Id,Name,Nested", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "no report: a peer adds a member to a type that has no manifest entry")]
    public void A_type_outside_the_manifest_is_silent()
    {
        var output = Drive(Build(Rows), BuildProperties.None, Adds(new PeerMember("Wire", "Stranger", "Extra")));

        Assert.Equal("<no entry>", Seen(output, "Wire.Stranger"));
        Assert.Equal("Id,Name,Nested", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));
    }

    [Theory(DisplayName = "no report: a peer adds a member to the type of a route, query, [CurrentUser], [CurrentPat] "
                          + "or HttpContext parameter")]
    [InlineData("Slot")]
    [InlineData("Who")]
    [InlineData("Token")]
    public void The_type_of_a_parameter_that_is_no_body_is_silent(string type)
    {
        var output = Drive(
            Build(NotBodies), BuildProperties.None, Adds(new PeerMember("Wire", type, "Extra", Kind: "record")));

        Assert.Equal("Id", Seen(output, "Wire.Body"));
        Assert.Equal("<no entry>", Seen(output, "Wire." + type));
        Assert.Contains("Extra", Members(output, "Wire." + type));
        Assert.Empty(Reports(output));

        var control = Drive(Build(NotBodies), BuildProperties.None, Adds(Extra));
        Assert.Equal("Body", At(Assert.Single(Reports(control))));
    }

    [Fact(DisplayName = "no report: a referenced-assembly type has no entry, nor has a source type of its name")]
    public void A_type_of_a_referenced_assembly_is_silent()
    {
        var library = GeneratorCompileHarness.Compile(
            "Library", Foreign, GeneratorCompileHarness.PlatformReferences());
        var references = new[] { library.ToMetadataReference() };
        var shadow = Text("namespace Lib { public partial class Dto { public int Extra { get; set; } } }");

        var output = Drive(Build(references, ForeignUse), BuildProperties.None, shadow);
        Assert.Equal("<no entry>", Seen(output, "Lib.Dto"));
        Assert.Equal("Id", Seen(output, "Wire.Body"));
        Assert.Empty(Reports(output));

        var control = Drive(Build(references, ForeignUse), BuildProperties.None, Adds(Extra));
        Assert.Equal("Body", At(Assert.Single(Reports(control))));
    }

    [Fact(DisplayName = "no report: a manifest without #ignore is not read; with it the same peer is reported")]
    public void A_manifest_without_the_ignore_entry_is_silent()
    {
        var body = PeerAddedMemberAnalyzerTests.Entry("Wire.Body", "Id");

        var without = PeerAddedMemberAnalyzerTests.Manual(body, PeerAddedMemberAnalyzerTests.Plain);
        Assert.Contains("Extra", Members(without, "Wire.Body"));
        Assert.Empty(Reports(without));

        var with = PeerAddedMemberAnalyzerTests.Manual(
            body + PeerAddedMemberAnalyzerTests.Entry("#ignore", ""), PeerAddedMemberAnalyzerTests.Plain);
        Assert.Contains("property Extra", Assert.Single(Reports(with)).GetMessage());
    }

    public static TheoryData<string, string, string> Shapes()
    {
        static string Action(string verbs, string name, string parameters) =>
            $"{verbs} public Task<Outcome<int>> {name}({parameters}) => throw new NotImplementedException();";

        var data = new TheoryData<string, string, string>
        {
            {
                Controller(
                    Action("[Post(\"go\")]", "Go", "Body body") + Action("[Post(\"again\")]", "Again", "Body body")),
                "Body", "class"
            },
            { Controller(Action("[Put(\"twice\")][Post(\"twice\")]", "Twice", "Body body")), "Body", "class" },
            { Controller(Action("[Post(\"pair\")]", "Pair", "Body first, Body second")), "Body", "class" },
            { Controller(Action("[Post(\"pick\")]", "PickIt", "Pick body")), "Pick", "record" },
        };
        return data;
    }

    // Pick is also the positional shape of the [McpTool] of this source, so a row that gives a REST action to it
    // shares one body type between a REST action and a tool.
    private static string Controller(string actions) => $$"""
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                {{actions}}
            }

            public partial class Body { public string? Name { get; set; } public int Id { get; set; } }

            public sealed partial record Pick(string Label);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<int>> Make(Pick pick, [CurrentUser] Guid caller) =>
                    throw new NotImplementedException();
            }
        }
        """;

    [Theory(DisplayName = "one report per type naming every added member: several actions, a double verb, two "
                          + "parameters of one type, a REST action and a tool sharing one body")]
    [MemberData(nameof(Shapes))]
    public void A_type_is_reported_once_with_every_added_member(string source, string type, string kind)
    {
        var output = Drive(
            Build(source), BuildProperties.None,
            Adds(new PeerMember("Wire", type, "Extra", Kind: kind), "A.g.cs"),
            Adds(new PeerMember("Wire", type, "More", Kind: kind), "B.g.cs"));

        var report = Assert.Single(Reports(output));
        Assert.Equal(type, At(report));
        Assert.Contains($"Wire.{type} has public properties Extra, More", report.GetMessage());
        // The shape the tool alone reads has its own entry: the tool path reaches a type without a REST action.
        Assert.NotEqual("<no entry>", Seen(output, "Wire.Pick"));
    }

    [Fact(DisplayName = "a configured-only root is reported once with every added member")]
    public void A_configured_only_root_is_reported_once()
    {
        var output = Drive(
            Build(PeerAddedMemberAnalyzerTests.Attributes, Cfg),
            Props(("JsonLiteRootAttributes", "Wire.RootAttribute")),
            Adds(new PeerMember("Wire", "Cfg", "Extra"), "A.g.cs"),
            Adds(new PeerMember("Wire", "Cfg", "More"), "B.g.cs"));

        Assert.Equal("A", Seen(output, "Wire.Cfg"));
        var report = Assert.Single(Reports(output));
        Assert.Equal("Cfg", At(report));
        Assert.Contains("Wire.Cfg has public properties Extra, More", report.GetMessage());
    }

    [Fact(DisplayName = "#pragma warning disable APILITE031 at a type's declaration removes that type's report only")]
    public void A_pragma_at_the_declaration_removes_the_report()
    {
        const string Disable = "#pragma warning disable APILITE031\n";
        const string Restore = "#pragma warning restore APILITE031\n";
        var source = Rows
            .Replace("    public partial class Body", Disable + "    public partial class Body")
            .Replace("    public partial class Inner", Restore + "    public partial class Inner");
        Assert.Contains("#pragma warning restore", source);
        var inner = Adds(new PeerMember("Wire", "Inner", "Deep"), "B.g.cs");
        var output = Drive(Build(source), BuildProperties.None, Adds(Extra, "A.g.cs"), inner);

        Assert.Equal("Inner", At(Assert.Single(Reports(output))));
        var suppressed = PeerAddedMemberAnalyzerTests.Reports(output, reportSuppressed: true);
        Assert.Equal(["Body", "Inner"], suppressed.Select(At).Order(StringComparer.Ordinal));
        Assert.Equal("Body", At(Assert.Single(suppressed, d => d.IsSuppressed)));
    }

    [Fact(DisplayName = ".editorconfig severity none removes the report; error shows the file is read")]
    public void An_editorconfig_severity_none_removes_the_report()
    {
        static Compilation Under(string severity)
        {
            var compilation = Build(Rows);
            var provider = new EditorConfig(severity);
            return Drive(
                compilation.WithOptions(compilation.Options.WithSyntaxTreeOptionsProvider(provider)),
                BuildProperties.None, Adds(Extra));
        }

        var none = Under("none");
        Assert.Equal("Id,Name,Nested", Seen(none, "Wire.Body"));
        Assert.Empty(Reports(none));

        var error = Assert.Single(Reports(Under("error")));
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
    }

    [Fact(DisplayName = "the default is Warning: with no configuration the report is a Warning that is not suppressed")]
    public void Warning_is_the_default()
    {
        var report = Assert.Single(Reports(Drive(Build(Rows), BuildProperties.None, Adds(Extra))));

        Assert.Equal(Id, report.Id);
        Assert.Equal(DiagnosticSeverity.Warning, report.Severity);
        Assert.Equal(DiagnosticSeverity.Warning, report.DefaultSeverity);
        Assert.False(report.IsSuppressed);
    }

    [Theory(DisplayName = "a peer-added member is reported on a type reached only through a collection element, a "
                          + "nullable struct, a record struct, a base type or a Dictionary value")]
    [InlineData("Elem", "class")]
    [InlineData("Pinned", "record struct")]
    [InlineData("Slab", "record struct")]
    [InlineData("Basis", "class")]
    [InlineData("Val", "class")]
    public void A_type_reached_through_a_surface_is_reported(string type, string kind)
    {
        var output = Drive(
            Build(Surfaces), BuildProperties.None, Adds(new PeerMember("Wire", type, "Extra", Kind: kind)));

        Assert.NotEqual("<no entry>", Seen(output, "Wire." + type));
        var report = Assert.Single(Reports(output));
        Assert.Equal(type, At(report));
        Assert.Contains($"Wire.{type} has public property Extra", report.GetMessage());
    }

    [Fact(DisplayName = "a row with ApiLiteJson=stj reports the same type with the same message")]
    public void The_stj_path_reports_the_same_message()
    {
        var elem = new PeerMember("Wire", "Elem", "Extra");
        var jsonlite = Assert.Single(Reports(Drive(Build(Surfaces), BuildProperties.None, Adds(elem))));
        var stj = Assert.Single(Reports(Drive(Build(Surfaces), Props(("ApiLiteJson", "stj")), Adds(elem))));

        Assert.Equal(jsonlite.GetMessage(), stj.GetMessage());
        Assert.Equal(At(jsonlite), At(stj));
        Assert.Equal(jsonlite.Severity, stj.Severity);
    }

    // The severities an .editorconfig gives through dotnet_diagnostic, resolved per source path as the compiler does.
    private sealed class EditorConfig : SyntaxTreeOptionsProvider
    {
        private readonly AnalyzerConfigSet set;

        public EditorConfig(string severity) =>
            set = AnalyzerConfigSet.Create(ImmutableArray.Create(AnalyzerConfig.Parse(
                $"root = true\n\n[*.cs]\ndotnet_diagnostic.{Id}.severity = {severity}\n", "/proj/.editorconfig")));

        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
            GeneratedKind.Unknown;

        public override bool TryGetDiagnosticValue(
            SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = default;
            return Path.IsPathRooted(tree.FilePath)
                && set.GetOptionsForSourcePath(tree.FilePath).TreeOptions.TryGetValue(diagnosticId, out severity);
        }

        public override bool TryGetGlobalDiagnosticValue(
            string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = default;
            return false;
        }
    }
}
