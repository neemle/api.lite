using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): when the two JSON paths can disagree about a member a peer adds to a type. A peer
// writes into a partial type; the paths disagree when the type has no base class yet, or inherits a property that can
// be overridden (virtual, abstract, an override that is not sealed) and that the ignore names drop Always.
[Trait("Layer", "Unit")]
public sealed class SeenMembersPerDeclarationTests
{
    private const string Source = """
        using System;
        using System.Text.Json.Serialization;
        namespace S
        {
            public delegate void Callback();
            public interface IShape { int Size { get; } }
            public partial interface IPartialShape { int Size { get; } }
            public partial struct PartialValue { public int N { get; set; } }
            public class Plain { public int N { get; set; } }
            public partial class PartialPlain { public int N { get; set; } }
            public class PartialBase { public int N { get; set; } }
            public partial class PartialFromPlain : PartialBase { }

            public class HiddenVirtual { [JsonIgnore] public virtual int V { get; set; } }
            public partial class FromHiddenVirtual : HiddenVirtual { }
            public abstract class HiddenAbstract { [JsonIgnore] public abstract int V { get; set; } }
            public partial class FromHiddenAbstract : HiddenAbstract { public override int V { get; set; } }
            public class SeenVirtual { public virtual int V { get; set; } }
            public partial class FromSeenVirtual : SeenVirtual { }
            public class HiddenPlain { [JsonIgnore] public int V { get; set; } }
            public partial class FromHiddenPlain : HiddenPlain { }

            public class Root { public virtual int V { get; set; } }
            public class HiddenOverride : Root { [JsonIgnore] public override int V { get; set; } }
            public partial class FromHiddenOverride : HiddenOverride { }
            public class SealedOverride : Root { [JsonIgnore] public sealed override int V { get; set; } }
            public partial class FromSealedOverride : SealedOverride { }
            public class OtherName : Root { [JsonIgnore] public int Other { get; set; } }
            public partial class FromOtherName : OtherName { }
            public partial class FromUnrelated : Plain { public int M { get; set; } }
        }
        """;

    private static readonly Lazy<Microsoft.CodeAnalysis.CSharp.CSharpCompilation> Compiled = new(() =>
        GeneratorCompileHarness.Compile("PerDeclaration", Source, GeneratorCompileHarness.FrameworkReferences()));

    private static bool Matters(string name) =>
        SeenMembers.PerDeclarationMatters(
            Compiled.Value.GetTypeByMetadataName("S." + name)!, WireMembers.DefaultIgnoreNames, new SeenMembersCache());

    [Theory(DisplayName = "a partial type with no base class yet matters: a peer can give it one and an override of "
                          + "its member in one go")]
    [InlineData("PartialPlain", true)]
    [InlineData("Plain", false)]
    [InlineData("PartialFromPlain", false)]
    public void A_partial_type_with_no_base_matters(string name, bool expected) =>
        Assert.Equal(expected, Matters(name));

    [Theory(DisplayName = "a type that is no class declaration, or has no base type, is asked without a failure")]
    [InlineData("Callback")]
    [InlineData("IShape")]
    [InlineData("IPartialShape")]
    [InlineData("PartialValue")]
    public void Other_shapes_of_type_do_not_matter(string name) => Assert.False(Matters(name));

    [Theory(DisplayName = "a partial type matters when it inherits a property that can be overridden and the ignore "
                          + "names drop Always, and not otherwise")]
    [InlineData("FromHiddenVirtual", true)]
    [InlineData("FromHiddenAbstract", true)]
    [InlineData("FromSeenVirtual", false)]
    [InlineData("FromHiddenPlain", false)]
    [InlineData("FromHiddenOverride", true)]
    [InlineData("FromSealedOverride", false)]
    [InlineData("FromOtherName", false)]
    [InlineData("FromUnrelated", false)]
    public void An_inherited_hidden_property_that_can_be_overridden_matters(string name, bool expected) =>
        Assert.Equal(expected, Matters(name));
}
