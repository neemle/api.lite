using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// The predicate works out an attribute class's name and an enum's field by value once per run, through a cache the
// caller owns (SeenMembersCache). These rows pin that the cache changes no answer (first field wins for a value several
// fields share, a custom-numbered enum, a keyword namespace, many small types through the analyzer) and that it is
// no static state. The cost rows are the reviewer attack tests of the fifth FULL pass.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberCacheTests
{
    private const string Ignore =
        "Wire.HideFirstAttribute,Wire.HideLastAttribute,Wire.HideAttribute,event.HideAttribute";

    // Two enums that give value 7 to two fields: Always is first in one and last in the other.
    private const string Shapes = """
        namespace Wire
        {
            public enum CondFirst { Always = 7, Alias = 7 }
            public enum CondLast { Alias = 7, Always = 7 }
            public enum Cond { Never = 0, Always = 7, WhenWritingNull = 8 }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideFirstAttribute(CondFirst condition) : Attribute { }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideLastAttribute(CondLast condition) : Attribute { }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAttribute(Cond condition) : Attribute { }
        }

        namespace @event
        {
            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAttribute : Attribute { }
        }
        """;

    private static string Names(Diagnostic report) => report.GetMessage();

    private static Diagnostic Single(string members) => Assert.Single(Reports(Manual(
        Entry("Wire.Body", "Id") + Entry("#ignore", Ignore),
        Shapes,
        "namespace Wire { public partial class Body { public int Id { get; set; } " + members + " } }")));

    [Fact(DisplayName = "a value shared by two fields is named by the first field with one of the four known names, "
                        + "whichever is declared last")]
    public void The_first_recognized_condition_of_a_shared_value_wins()
    {
        // Value 7 is Always in both enums: an alias is no condition (json.lite 0.1.1), so Alias declared first in
        // CondLast does not hide Always, and A to D are skipped; only the plain member E is reported.
        var output = Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", Ignore),
            Shapes,
            "namespace Wire { public partial class Body { public int Id { get; set; } "
            + "[HideFirst(CondFirst.Always)] public int A { get; set; } "
            + "[HideFirst(CondFirst.Alias)] public int B { get; set; } "
            + "[HideLast(CondLast.Always)] public int C { get; set; } "
            + "[HideLast(CondLast.Alias)] public int D { get; set; } public int E { get; set; } } }");

        var report = Assert.Single(Reports(output));
        Assert.Contains("Wire.Body has public property E that", Names(report));
    }

    [Fact(DisplayName = "a custom-numbered enum is read by field, the cache serving each property of a type in turn")]
    public void A_custom_numbered_enum_is_resolved_through_the_cache()
    {
        var report = Single(
            "[Hide(Cond.Always)] public int A { get; set; } "
            + "[Hide(Cond.WhenWritingNull)] public int B { get; set; } "
            + "[Hide(Cond.Never)] public int C { get; set; } "
            + "[Hide(Cond.Always)] public int D { get; set; }");

        Assert.Contains("Wire.Body has public properties B, C that", Names(report));
    }

    [Fact(DisplayName = "an ignore attribute in a namespace named like a keyword is matched by its metadata name")]
    public void A_keyword_namespace_attribute_is_an_ignore_marker()
    {
        var output = Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", "event.HideAttribute"),
            Shapes,
            "namespace Wire { public partial class Body { public int Id { get; set; } "
            + "[@event.Hide] public int Extra { get; set; } } }");

        Assert.Empty(Reports(output));
    }

    [Fact(DisplayName = "2048 small types, half with an ignored peer member, give one report each for the rest")]
    public void Many_small_types_are_each_diffed_once()
    {
        const int count = 2048;
        var body = new StringBuilder("namespace Wire { [ApiController(\"rows\")] public sealed class RowsController { ")
            .Append("[Post(\"go\")] public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException(); ")
            .Append("} public partial class Body {");
        var peer = new StringBuilder("namespace Wire {");
        for (var i = 0; i < count; i++)
        {
            body.Append("public T").Append(i).Append(" P").Append(i).Append(" { get; set; } = new(); ");
            peer.Append("public partial class T").Append(i).Append(" { ")
                .Append(i % 2 == 0 ? "[Hide(Cond.Always)] " : "").Append("public int Extra { get; set; } }\n");
        }
        body.Append('}');
        for (var i = 0; i < count; i++)
            body.Append(" public partial class T").Append(i).Append(" { public int Id { get; set; } }");
        body.Append(" }");
        peer.Append('}');

        var outcome = GeneratorCompileHarness.Run(
            Manual("", Shapes, body.ToString()),
            new BuildProperties(new Dictionary<string, string>
            {
                ["build_property.JsonLiteIgnoreAttributes"] = "Wire.HideAttribute",
            }),
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer.ToString()));
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var reports = Reports(outcome.Output);
        Assert.Equal(count / 2, reports.Length);
        Assert.Equal(
            Enumerable.Range(0, count).Where(i => i % 2 == 1).Select(i => "Wire.T" + i).Order(StringComparer.Ordinal),
            reports.Select(r => r.GetMessage().Split(' ')[0]).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the cache is owned by its caller: no static field holds a cache or a symbol map")]
    public void The_cache_is_no_static_state()
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        Assert.Empty(typeof(SeenMembersCache).GetFields(all));
        Assert.DoesNotContain(
            typeof(SeenMembers).GetFields(all).Concat(typeof(PeerAddedMemberAnalyzer).GetFields(all)),
            f => f.FieldType == typeof(SeenMembersCache));
    }
}
