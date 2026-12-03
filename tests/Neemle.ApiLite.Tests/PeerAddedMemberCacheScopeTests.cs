using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// The cache (SeenMembersCache) is meant to live for a whole run: one per analyzer compilation start and one per
// manifest generator Render. These rows pin the scope and the comparisons of its two maps. The cost rows count what a
// run allocates for many types that share one attribute class with a long metadata name: a cache made per Members call
// would rebuild that name per type. Round R3 of APIL-52 (tests only).
[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberCacheScopeTests
{
    private const int Count = 1024;
    private const int Depth = 256;
    private const long Budget = 200L * 1024 * 1024;

    private static readonly string Deep = string.Join(".", Enumerable.Repeat("Layer", Depth));

    // Count small types, each with a property that carries the long-named attribute (condition Never: it stays).
    private static string Types()
    {
        var source = new StringBuilder("namespace Wire { public enum Cond { Never = 0, Always = 7 }\n");
        for (var i = 0; i < Count; i++)
            source.Append("public partial class T").Append(i).Append(" { public int Id { get; set; } [global::")
                .Append(Deep).Append(".HideAttribute(Wire.Cond.Never)] public int Peer { get; set; } }\n");
        return source.Append("}\nnamespace ").Append(Deep)
            .Append(" { public sealed class HideAttribute : System.Attribute ")
            .Append("{ public HideAttribute(Wire.Cond c) { } } }\n")
            .ToString();
    }

    // Binds every attribute before the measure, so the run is charged for its own work and not the compiler's.
    private static void Bind(Compilation compilation)
    {
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        foreach (var type in compilation.GlobalNamespace.GetNamespaceMembers().SelectMany(n => n.GetTypeMembers()))
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
                foreach (var attribute in property.GetAttributes())
                    _ = attribute.ConstructorArguments;
    }

    [Fact(DisplayName = "the analyzer shares one cache over a compilation: a long attribute name is built once")]
    public void The_analyzer_builds_a_shared_attribute_name_once()
    {
        var entries = new StringBuilder(Entry("#ignore", Deep + ".HideAttribute"));
        for (var i = 0; i < Count; i++) entries.Append(Entry("Wire.T" + i, "Id"));
        var compilation = Manual(entries.ToString(), Types());
        Bind(compilation);

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var reports = Reports(compilation);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.Equal(Count, reports.Length);
        Assert.True(allocated < Budget, $"the analyzer allocated {allocated:N0} bytes; budget {Budget:N0}");
    }

    [Fact(DisplayName = "the manifest generator shares one cache over a Render: a long attribute name is built once")]
    public void The_generator_builds_a_shared_attribute_name_once()
    {
        var body = new StringBuilder("namespace Wire { [ApiController(\"rows\")] public sealed class RowsController { ")
            .Append("[Post(\"go\")] public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException(); ")
            .Append("} public partial class Body {");
        for (var i = 0; i < Count; i++)
            body.Append("public T").Append(i).Append(" P").Append(i).Append(" { get; set; } = new(); ");
        var compilation = Manual("", body.Append("} }\n").ToString(), Types());
        Bind(compilation);
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = Deep + ".HideAttribute",
        });

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var outcome = GeneratorCompileHarness.Run(compilation, properties, new SeenMembersGenerator());
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Contains("Wire.T" + (Count - 1), outcome.Text("ApiLite.SeenMembers.g.cs"));
        Assert.True(allocated < Budget, $"the generator allocated {allocated:N0} bytes; budget {Budget:N0}");
    }

    [Fact(DisplayName = "no type of the generator assembly holds a cache or a map of symbols in a static field")]
    public void No_type_holds_the_cache_statically()
    {
        const BindingFlags all =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var holders = typeof(SeenMembersCache).Assembly.GetTypes()
            .Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .SelectMany(t => t.GetFields(all))
            .Where(f => f.FieldType.ToString().Contains("SeenMembersCache", StringComparison.Ordinal))
            .Select(f => f.DeclaringType + "." + f.Name);

        Assert.Empty(holders);
        Assert.Empty(typeof(SeenMembersCache).GetFields(all));
    }

    // Value 4294967297 has the hash code of 0, as every (n * 4294967297) does.
    [Fact(DisplayName = "an Always constant is compared by value: a constant with the same hash code is not Always")]
    public void Always_is_compared_by_value_not_by_hash()
    {
        const string source = """
            namespace Wire
            {
                public enum Wide : long { Always = 0, Never = 4294967297 }

                public sealed class HideAttribute(Wide condition) : Attribute { }

                public partial class Body
                {
                    public int Id { get; set; }
                    [Hide(Wide.Never)] public int Kept { get; set; }
                    [Hide(Wide.Always)] public int Skipped { get; set; }
                }
            }
            """;

        var report = Assert.Single(Reports(Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", "Wire.HideAttribute"), source)));
        Assert.Contains("Wire.Body has public property Kept that", report.GetMessage());
    }

    [Fact(DisplayName = "an Always constant shared with any earlier field is not Always, not only the one before")]
    public void Every_earlier_field_is_checked_for_a_shared_value()
    {
        const string source = """
            namespace Wire
            {
                public enum Shadow { Alias = 7, Other = 1, Always = 7 }

                public sealed class HideAttribute(Shadow condition) : Attribute { }

                public partial class Body
                {
                    public int Id { get; set; }
                    [Hide(Shadow.Always)] public int Kept { get; set; }
                }
            }
            """;

        var report = Assert.Single(Reports(Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", "Wire.HideAttribute"), source)));
        Assert.Contains("Wire.Body has public property Kept that", report.GetMessage());
    }

    [Fact(DisplayName = "two enums with one simple name keep their own Always constant")]
    public void Condition_types_of_one_simple_name_do_not_share_an_entry()
    {
        const string source = """
            namespace Left { public enum Cond { Never = 0, Always = 7 } }
            namespace Right { public enum Cond { Always = 0, Never = 7 } }
            namespace Wire
            {
                public sealed class HideLeftAttribute(Left.Cond condition) : Attribute { }
                public sealed class HideRightAttribute(Right.Cond condition) : Attribute { }

                public partial class Body
                {
                    public int Id { get; set; }
                    [HideLeft(Left.Cond.Always)] public int First { get; set; }
                    [HideRight(Right.Cond.Never)] public int Second { get; set; }
                }
            }
            """;

        var report = Assert.Single(Reports(Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", "Wire.HideLeftAttribute,Wire.HideRightAttribute"), source)));
        Assert.Contains("Wire.Body has public property Second that", report.GetMessage());
    }
}
