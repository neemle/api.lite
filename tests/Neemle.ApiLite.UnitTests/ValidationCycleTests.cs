using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCycleTests
{
    private const string Id = "APILITE045";

    private const string Self = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public A? Next { get; set; } }
        """;

    private const string Two = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? B { get; set; } }
        public sealed class B { [Valid] public A? A { get; set; } }
        """;

    private const string Three = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? B { get; set; } }
        public sealed class B { [Valid] public C? C { get; set; } }
        public sealed class C { [Valid] public A? A { get; set; } }
        """;

    private const string Listed = """
        public sealed class A { [Required] public string? Name { get; set; }
            [Valid] public List<A>? Items { get; set; } }
        """;

    private const string Arrayed = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B[]? Bs { get; set; } }
        public sealed class B { [Valid] public A[]? As { get; set; } }
        """;

    private const string NullableListed = """
        public sealed class A { [Required] public string? Name { get; set; }
            [Valid] public List<A?>? Items { get; set; } }
        """;

    private const string Wrapped = """
        public sealed class A { [Required] public string? Name { get; set; }
            [Valid] public Optional<A> Next { get; set; } }
        """;

    private const string Inherited = """
        public class Node { [Valid] public Leaf? Child { get; set; } }
        public sealed class Leaf : Node { [Required] public string? Name { get; set; } }
        """;

    private const string Separate = """
        public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? B { get; set; } }
        public sealed class B { [Valid] public A? A { get; set; } }
        public sealed class C { [Required] public string? Name { get; set; } [Valid] public C? Next { get; set; } }
        """;

    private const string Around = """
        public sealed class R { [Valid] public A? In { get; set; } }
        public sealed class A { [Valid] public A? Next { get; set; } [Valid] public D? Out { get; set; } }
        public sealed class D { [Required] public string? Code { get; set; } }
        """;

    private const string Choices = """
        public sealed class H { [Required] public string? Name { get; set; } [Valid] public T? To { get; set; } }
        public sealed class T
        {
            [Valid] public M? Also { get; set; }
            [Valid] public H? Zed { get; set; }
            [Valid] public H? Yes { get; set; }
        }
        public sealed class M { [Valid] public H? Back { get; set; } }
        """;

    private const string Diamond = """
        public sealed class A
        {
            [Valid] public B? B { get; set; }
            [Valid] public C? C { get; set; }
            [Valid] public D? First { get; set; }
            [Valid] public D? Second { get; set; }
        }
        public sealed class B { [Valid] public D? D { get; set; } }
        public sealed class C { [Valid] public List<D>? Ds { get; set; } }
        public sealed class D { [Required] public string? Code { get; set; } }
        """;

    private static string Way(Diagnostic found)
    {
        var text = found.GetMessage();
        var from = text.IndexOf('(') + 1;
        return text[from..text.IndexOf(')', from)];
    }

    private static string[] Ways(string source) =>
        [.. RunWithWatchdog(() => Build(source)).Findings(Id).Select(Way).Order(StringComparer.Ordinal)];

    public static TheoryData<string, string[]> Cycles => new()
    {
        { Self, ["Probe.A.Next -> Probe.A"] },
        { Two, ["Probe.A.B -> Probe.B.A -> Probe.A", "Probe.B.A -> Probe.A.B -> Probe.B"] },
        {
            Three,
            [
                "Probe.A.B -> Probe.B.C -> Probe.C.A -> Probe.A", "Probe.B.C -> Probe.C.A -> Probe.A.B -> Probe.B",
                "Probe.C.A -> Probe.A.B -> Probe.B.C -> Probe.C",
            ]
        },
        { Listed, ["Probe.A.Items -> Probe.A"] },
        { Arrayed, ["Probe.A.Bs -> Probe.B.As -> Probe.A", "Probe.B.As -> Probe.A.Bs -> Probe.B"] },
        { NullableListed, ["Probe.A.Items -> Probe.A"] },
        { Wrapped, ["Probe.A.Next -> Probe.A"] },
        { Inherited, ["Probe.Leaf.Child -> Probe.Leaf"] },
        {
            Separate,
            ["Probe.A.B -> Probe.B.A -> Probe.A", "Probe.B.A -> Probe.A.B -> Probe.B", "Probe.C.Next -> Probe.C"]
        },
        { Around, ["Probe.A.Next -> Probe.A"] },
    };

    [Theory(DisplayName = "[SEC][UC-025] every [Valid] member on a cycle, and no other, is an error that names the "
                          + "way back to its type")]
    [MemberData(nameof(Cycles))]
    public void Each_member_on_a_cycle_is_reported(string source, string[] ways)
    {
        var built = RunWithWatchdog(() => Build(source));

        Assert.Equal(ways, built.Findings(Id).Select(Way).Order(StringComparer.Ordinal));
        Assert.Equal(ways.Length, built.Run.Diagnostics.Length);
        Assert.All(built.Run.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Empty(built.Run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact(DisplayName = "[SEC][UC-025] the message names the member, the way back and both remedies")]
    public void The_message_is_stated_in_full()
    {
        var found = Assert.Single(RunWithWatchdog(() => Build(Self)).Findings(Id));

        Assert.Equal(
            "The [Valid] on 'Probe.A.Next' is on a cycle of nested objects (Probe.A.Next -> Probe.A), so the "
            + "generated validator does not follow it. Remove [Valid] on a member of the cycle and check that value "
            + "in the action, or break the cycle.", found.GetMessage());
    }

    [Fact(DisplayName = "[UC-025] the way back is a shortest one, and of equal ones the first by member name")]
    public void The_way_back_is_the_shortest_then_ordinal()
    {
        Assert.Equal(
            [
                "Probe.H.To -> Probe.T.Yes -> Probe.H",
                "Probe.M.Back -> Probe.H.To -> Probe.T.Also -> Probe.M",
                "Probe.T.Also -> Probe.M.Back -> Probe.H.To -> Probe.T",
                "Probe.T.Yes -> Probe.H.To -> Probe.T",
                "Probe.T.Zed -> Probe.H.To -> Probe.T",
            ],
            Ways(Choices));
    }

    [Fact(DisplayName = "[UC-025] the way back is found breadth first: of two ways the shorter one is named")]
    public void The_way_back_is_not_found_depth_first()
    {
        const string Source = """
            public sealed class A { [Required] public string? Name { get; set; } [Valid] public B? Go { get; set; } }
            public sealed class B { [Valid] public D? Aa { get; set; } [Valid] public C? Bb { get; set; } }
            public sealed class C { [Valid] public E? On { get; set; } }
            public sealed class D { [Valid] public A? Back { get; set; } }
            public sealed class E { [Valid] public A? Back { get; set; } }
            """;

        var way = RunWithWatchdog(() => Build(Source)).Findings(Id)
            .Select(Way).Single(text => text.StartsWith("Probe.A.Go", Ordinal));

        Assert.Equal("Probe.A.Go -> Probe.B.Aa -> Probe.D.Back -> Probe.A", way);
    }

    [Fact(DisplayName = "[UC-025] a cycle of [Valid] members that holds no other rule is reported as a cycle")]
    public void A_cycle_without_another_validation_rule_is_reported()
    {
        const string Source = """
            public sealed class A { [Valid] public B? B { get; set; } }
            public sealed class B { [Valid] public A? A { get; set; } }
            """;

        Assert.Equal(
            ["Probe.A.B -> Probe.B.A -> Probe.A", "Probe.B.A -> Probe.A.B -> Probe.B"],
            Ways(Source));
    }

    [Fact(DisplayName = "[UC-025] a diamond and a target used twice are not reported, compile and cascade")]
    public void A_diamond_is_silent_and_cascaded()
    {
        var built = RunWithWatchdog(() => Build(Diamond));
        var assembly = RunWithWatchdog(built.Load);
        var bad = New(assembly, "D", ("Code", null));
        var list = Activator.CreateInstance(typeof(List<>).MakeGenericType(bad.GetType()))!;
        list.GetType().GetMethod("Add")!.Invoke(list, [bad]);

        Assert.Empty(built.Run.Diagnostics);
        Assert.All(
            new (string Member, object Value)[]
            {
                ("B", New(assembly, "B", ("D", bad))), ("C", New(assembly, "C", ("Ds", list))), ("First", bad),
                ("Second", bad),
            },
            set => Assert.Equal("Code is required", One(assembly, New(assembly, "A", set))));
    }

    private static TextSpan Marker(string text, string before) =>
        new(text.IndexOf(before, Ordinal) + before.Length, "Valid".Length);

    [Theory(DisplayName = "[UC-025] the error stands at the [Valid] attribute, on the base member or the override")]
    [InlineData(Self, "Probe.A.Next -> Probe.A", "public string? Name { get; set; } [")]
    [InlineData(Inherited, "Probe.Leaf.Child -> Probe.Leaf", "public class Node { [")]
    [InlineData(
        """
        public class Node { [Valid] public virtual Leaf? Next { get; set; } }
        public sealed class Leaf : Node
        {
            [Required] public string? Name { get; set; }
            /* own */ [Valid] public override Leaf? Next { get; set; }
        }
        """, "Probe.Leaf.Next -> Probe.Leaf", "/* own */ [")]
    public void The_error_stands_at_the_attribute(string source, string way, string before)
    {
        var built = RunWithWatchdog(() => Build(source));
        var found = Assert.Single(built.Findings(Id));

        Assert.Equal(way, Way(found));
        Assert.Equal(Marker(Usings + source, before), found.Location.SourceSpan);
        Assert.Equal(
            built.Source.SyntaxTrees.Single().GetText().Lines.GetLinePosition(found.Location.SourceSpan.Start),
            found.Location.GetLineSpan().StartLinePosition);
    }

    private static MetadataReference Based(bool image)
    {
        const string Base = "using Neemle.ApiLite.Validation;\nnamespace Lib;\n"
            + "public class Base<T> where T : class { [Valid] public T? Next { get; set; } }";
        var library = GeneratorCompileHarness.Compile(
            "CycleBase", Base, GeneratorCompileHarness.PlatformReferences());
        if (!image) return library.ToMetadataReference();
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    [Theory(DisplayName = "[SEC][UC-025] a [Valid] with no source in this compilation is reported at the holding type")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_referenced_attribute_is_reported_at_the_holder(bool image)
    {
        const string Consumer = "public sealed class A : Lib.Base<A> { [Required] public string? Name { get; set; } }";
        var compilation = GeneratorCompileHarness.Compile(
            "CycleConsumer", Usings + Consumer, [.. GeneratorCompileHarness.PlatformReferences(), Based(image)]);

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        var found = Assert.Single(run.Diagnostics);
        Assert.Equal((Id, "Probe.A.Next -> Probe.A"), (found.Id, Way(found)));
        Assert.Equal(
            new TextSpan((Usings + Consumer).IndexOf("class A", Ordinal) + 6, 1), found.Location.SourceSpan);
    }

    [Fact(DisplayName = "[UC-025] a type declared in two parts is reported once for its member")]
    public void A_partial_type_is_reported_once()
    {
        const string Parts = """
            public sealed partial class A { [Required] public string? Name { get; set; } }
            public sealed partial class A { [Valid] public A? Next { get; set; } }
            """;

        Assert.Equal(["Probe.A.Next -> Probe.A"], Ways(Parts));
    }

    [Fact(DisplayName = "[UC-025] an edit outside a type on a cycle leaves its read output unchanged")]
    public void The_report_data_compares_by_value()
    {
        var before = GeneratorCompileHarness.Parse(Usings + Self, path: "Model.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "CycleIncremental", [before], GeneratorCompileHarness.PlatformReferences());
        var driver = CSharpGeneratorDriver.Create(
            [new ValidationGenerator().AsSourceGenerator()], optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true))
            .RunGenerators(compilation);
        var after = GeneratorCompileHarness.Parse(
            Usings + Self + "\npublic sealed class Idle { }\n", path: "Model.cs");

        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(before, after));

        var result = driver.GetRunResult().Results.Single();
        Assert.Equal(Id, Assert.Single(result.Diagnostics).Id);
        Assert.All(
            result.TrackedSteps[ValidationGenerator.ReadStep].SelectMany(step => step.Outputs),
            output => Assert.True(
                output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                $"read step: {output.Reason}"));
    }
}
