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

    private static readonly Type[] SymbolHolders =
        [typeof(ISymbol), typeof(Compilation), typeof(SemanticModel), typeof(SyntaxTree), typeof(SyntaxNode),
         typeof(SyntaxReference), typeof(SeenMembersCache)];

    // Whether a field of this type (an array's element, a generic type's arguments, recursively) can hold a symbol,
    // a compilation, a semantic model, a syntax tree, node or reference, or the cache that holds symbols.
    private static bool HoldsSymbols(Type type) =>
        type.IsArray
            ? HoldsSymbols(type.GetElementType()!)
            : SymbolHolders.Any(h => h.IsAssignableFrom(type)) || type.GenericTypeArguments.Any(HoldsSymbols);

    [Fact(DisplayName = "no static field of the generator assembly can hold a symbol, compilation, semantic model, "
        + "syntax or SeenMembersCache, itself, as an array element or as a generic argument")]
    public void No_static_field_holds_symbols_or_the_cache()
    {
        const BindingFlags all =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var holders = typeof(SeenMembersCache).Assembly.GetTypes()
            .Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .SelectMany(t => t.GetFields(all))
            .Where(f => HoldsSymbols(f.FieldType))
            .Select(f => f.DeclaringType + "." + f.Name + ": " + f.FieldType);

        Assert.Empty(holders);
    }

    [Theory(DisplayName = "the static-field scan sees symbol holders, arrays and generic arguments, not plain data")]
    [InlineData(typeof(INamedTypeSymbol), true)]
    [InlineData(typeof(Compilation), true)]
    [InlineData(typeof(SeenMembersCache), true)]
    [InlineData(typeof(System.Collections.Concurrent.ConcurrentDictionary<INamedTypeSymbol, string>), true)]
    [InlineData(typeof(System.Collections.Immutable.ImmutableArray<ISymbol>[]), true)]
    [InlineData(typeof(Lazy<Dictionary<SyntaxTree, int>>), true)]
    [InlineData(typeof(SyntaxNode[]), true)]
    [InlineData(typeof(Dictionary<string, int>), false)]
    [InlineData(typeof(System.Collections.Immutable.ImmutableArray<string>), false)]
    [InlineData(typeof(string[]), false)]
    public void The_static_field_scan_sees_what_it_is_meant_to(Type type, bool holds) =>
        Assert.Equal(holds, HoldsSymbols(type));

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

    [Fact(DisplayName = "an Always constant shared with any earlier field is still Always, not only the one before")]
    public void An_earlier_alias_does_not_override_the_always_condition()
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
                    public int Plain { get; set; }
                }
            }
            """;

        // Always shares its value with the earlier Alias: json.lite 0.1.1 still reads it as Always, so Kept is
        // skipped and only the plain member is reported.
        var report = Assert.Single(Reports(Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", "Wire.HideAttribute"), source)));
        Assert.Contains("Wire.Body has public property Plain that", report.GetMessage());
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
