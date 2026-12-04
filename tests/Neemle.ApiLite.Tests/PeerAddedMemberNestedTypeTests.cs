using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// A manifest names a nested type as Outer+Inner and a generic one with its arity (Outer`1+Inner), and the analyzer
// finds the type's entry from the type's own simple name first. A peer-added member of a nested type, of a nested
// type of a generic type, and of a nested type of a type in the global namespace is reported. Round R2 of APIL-52.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberNestedTypeTests
{
    private const string Namespaced = """
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public partial class Body
            {
                public Outer.Inside Nested { get; set; } = new();
                public Holder<int>.Slot Held { get; set; } = new();
            }

            public partial class Outer { public partial class Inside { public int Z { get; set; } } }

            public partial class Holder<T> { public partial class Slot { public int S { get; set; } } }
        }
        """;

    private const string Global = """
        [ApiController("globals")]
        public sealed class GlobalController
        {
            [Post("go")]
            public Task<Outcome<int>> Go(GlobalBody body) => throw new NotImplementedException();
        }

        public partial class GlobalBody { public GlobalOuter.GlobalInside Nested { get; set; } = new(); }

        public partial class GlobalOuter { public partial class GlobalInside { public int Z { get; set; } } }
        """;

    private static Compilation Peered(string source, string peer)
    {
        var outcome = GeneratorCompileHarness.Run(
            Manual("", source),
            BuildProperties.None,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer));
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        return outcome.Output;
    }

    [Theory(DisplayName = "a peer-added member of a nested type, also of a generic outer, is reported")]
    [InlineData("Wire.Outer+Inside", "Z", "Wire.Outer.Inside", "partial class Outer { partial class Inside { ")]
    [InlineData("Wire.Holder`1+Slot", "S", "Wire.Holder<T>.Slot", "partial class Holder<T> { partial class Slot { ")]
    public void A_nested_type_is_diffed(string key, string seen, string display, string opening)
    {
        var output = Peered(Namespaced, "namespace Wire { " + opening + "public int Extra { get; set; } } } }");

        Assert.Equal(seen, Seen(output, key));
        var report = Assert.Single(Reports(output));
        Assert.Contains(display + " has public property Extra that", report.GetMessage());
    }

    [Fact(DisplayName = "a peer-added member of a nested type of a global-namespace type is reported")]
    public void A_nested_type_in_the_global_namespace_is_diffed()
    {
        var output = Peered(
            Global, "partial class GlobalOuter { partial class GlobalInside { public int Extra { get; set; } } }");

        Assert.Equal("Z", Seen(output, "GlobalOuter+GlobalInside"));
        var report = Assert.Single(Reports(output));
        Assert.Contains("GlobalOuter.GlobalInside has public property Extra that", report.GetMessage());
    }
}
