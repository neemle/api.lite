using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (Neemle.JsonLite 0.1.1): the ignore policy the codec follows and the manifest and the envelope schema
// mirror. A property is ONE slot across its override chain and the most derived declaration that carries an ignore
// attribute decides (JSON-2); a Condition that is written as null, an array, a type or a value no known field has is
// JSONLITE004 and keeps the member, never reads as "no condition" (JSON-3); an alias declared before Always does not
// hide it. Each row compares what the generated codec writes with what the manifest lists for the type and what
// WireMembers.Ignore says.
[Trait("Layer", "Unit")]
public sealed class JsonLiteSlotPolicyTests
{
    private const string Unreadable = "JSONLITE004";

    private static (string Codec, Func<string, string[]> Listed, bool Reported) Run(
        string types, string configured = "")
    {
        var compilation = GeneratorCompileHarness.Compile("SlotPolicy", """
            using System;
            using System.Text.Json.Serialization;
            namespace Wire
            {
                public enum Cond { Alias = 1, Always = 1, Never = 2, WhenWritingNull = 3, WhenWritingDefault = 4 }
                public sealed class HideAttribute : Attribute
                {
                    public HideAttribute() { }
                    public HideAttribute(Cond condition) { Condition = condition; }
                    public object? Condition { get; set; }
                }
            """ + types + "}", GeneratorCompileHarness.PlatformReferences());
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = configured,
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new JsonCodecGenerator(), new SeenMembersGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.DoesNotContain(
            run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Id != Unreadable);
        var codec = GeneratorCompileHarness.Flat(run.Text("ApiLite.JsonCodecs.g.cs"));

        string[] Listed(string type)
        {
            var entry = Assert.Single(run.Output.Assembly.GetAttributes(),
                a => a.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                    && a.ConstructorArguments[0].Value as string == "Neemle.ApiLite.SeenMembers.v1:Wire." + type);
            return ((string)entry.ConstructorArguments[1].Value!).Split(',', StringSplitOptions.RemoveEmptyEntries);
        }

        return (codec, Listed, run.Diagnostics.Any(d => d.Id == Unreadable));
    }

    private static bool Writes(string codec, string member) =>
        codec.Contains($"WritePropertyName(\"{member}\")", StringComparison.Ordinal);

    [Fact(DisplayName = "an Always on the base declaration is inherited by an override that carries none: the codec "
                        + "leaves the member out and so do the manifest and the schema's reading")]
    public void An_override_without_an_attribute_defers_to_the_base_declaration()
    {
        var (codec, listed, _) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } public int Keep { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.False(Writes(codec, "X"));
        Assert.True(Writes(codec, "Own"));
        Assert.Equal(["Own"], listed("D"));
        Assert.Equal(["Keep"], listed("B"));
    }

    [Fact(DisplayName = "a Never on an override keeps a member the base declaration ignores Always, in the codec "
                        + "and in the manifest")]
    public void A_never_on_an_override_keeps_the_member()
    {
        var (codec, listed, _) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override int X { get; set; }
            }
            """);

        Assert.True(Writes(codec, "X"));
        Assert.Equal(["X"], listed("D"));
        Assert.Empty(listed("B"));
    }

    [Fact(DisplayName = "an Always on an override leaves out a member the base declaration keeps, in the codec "
                        + "and in the manifest")]
    public void An_always_on_an_override_leaves_the_member_out()
    {
        var (codec, listed, _) = Run("""
            public class B { public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [JsonIgnore] public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.False(Writes(codec, "X"));
        Assert.Equal(["Own"], listed("D"));
        Assert.Equal(["X"], listed("B"));
    }

    [Fact(DisplayName = "an attribute on the middle declaration of a three-level chain decides for the most "
                        + "derived one")]
    public void The_middle_declaration_decides_when_the_most_derived_has_none()
    {
        var (codec, listed, _) = Run("""
            public class A { public virtual int X { get; set; } }
            public class B : A { [JsonIgnore] public override int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.False(Writes(codec, "X"));
        Assert.Equal(["Own"], listed("D"));
    }

    [Theory(DisplayName = "a Condition that cannot be read or that no known field has is JSONLITE004 and keeps the "
                          + "member, in the codec and in the manifest (a null Condition is not 'no condition')")]
    [InlineData("[Hide(Condition = null)]")]
    [InlineData("[Hide(Condition = new int[] { 1 })]")]
    [InlineData("[Hide(Condition = typeof(int))]")]
    [InlineData("[Hide(Condition = 77)]")]
    public void An_unreadable_condition_keeps_the_member(string attribute)
    {
        var (codec, listed, reported) = Run($$"""
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D { {{attribute}} public int X { get; set; } public int Own { get; set; } }
            """, "Wire.HideAttribute");

        Assert.True(reported);
        Assert.Equal(["Own", "X"], listed("D"));
    }

    [Theory(DisplayName = "a condition that is written decides: Always (the first field with the value is an alias) "
                          + "leaves the member out, Never keeps it, and an attribute with no condition means Always")]
    [InlineData("[Hide]", false)]
    [InlineData("[Hide(Cond.Always)]", false)]
    [InlineData("[Hide(Condition = Cond.Always)]", false)]
    [InlineData("[Hide(Cond.Never)]", true)]
    [InlineData("[Hide(Cond.WhenWritingNull)]", true)]
    public void A_written_condition_decides(string attribute, bool written)
    {
        var (codec, listed, _) = Run($$"""
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D { {{attribute}} public int X { get; set; } public int Own { get; set; } }
            """, "Wire.HideAttribute");

        Assert.Equal(written, Writes(codec, "X"));
        Assert.Equal(written, listed("D").Contains("X"));
    }

    [Fact(DisplayName = "a property a more derived type hides with a method of the same name is left out of the "
                        + "derived type's codec, and the manifest of the derived type does not list it")]
    public void A_member_hidden_by_a_method_is_left_out_of_the_derived_type()
    {
        var (codec, listed, _) = Run("""
            public class B { public int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B { public new string X() => ""; public int Own { get; set; } }
            """);

        Assert.False(Writes(codec, "X"));
        Assert.Equal(["Own"], listed("D"));
    }
}
