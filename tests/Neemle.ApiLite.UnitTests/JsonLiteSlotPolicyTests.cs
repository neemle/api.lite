using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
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

    // The source every row starts from, left open inside namespace Wire: the condition enum (Alias first, so the
    // first field with the value is not the one json.lite reads) and an attribute of the consumer's own.
    private const string Prelude = """
        using System;
        using System.Text.Json.Serialization;
        namespace Wire
        {
            public enum Cond { Alias = 1, Always = 1, Never = 2, WhenWritingNull = 3, WhenWritingDefault = 4 }
            public enum Twin { Never = 5, Always = 5 }
            public sealed class HideAttribute : Attribute
            {
                public HideAttribute() { }
                public HideAttribute(Cond condition) { Condition = condition; }
                public object? Condition { get; set; }
            }
        """;

    private static (string Codec, Func<string, string[]> Listed, Diagnostic[] Reports) Run(
        string types, string configured = "")
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SlotPolicy", Prelude + types + "}", GeneratorCompileHarness.PlatformReferences());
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
        Assert.All(run.Diagnostics.Where(d => d.Id == Unreadable),
            d => Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, d.Severity));
        var codec = run.Text("ApiLite.JsonCodecs.g.cs");

        string[] Listed(string type)
        {
            var entry = Assert.Single(run.Output.Assembly.GetAttributes(),
                a => a.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                    && a.ConstructorArguments[0].Value as string == "Neemle.ApiLite.SeenMembers.v1:Wire." + type);
            return ((string)entry.ConstructorArguments[1].Value!).Split(',', StringSplitOptions.RemoveEmptyEntries);
        }

        return (codec, Listed, [.. run.Diagnostics.Where(d => d.Id == Unreadable)]);
    }

    // Whether the writer the codec registers for the type itself writes the member, in a WritePropertyName call. A type
    // with no registered writer fails here, so a member can never be absent only because nothing was emitted.
    private static bool Writes(string codec, string type, string member)
    {
        var body = JsonLiteCodec.WriterBody(codec, $"global::Wire.{type}");
        Assert.NotEmpty(body);
        return JsonLiteCodec.Names(body).Contains(member);
    }

    // Whether the text holds the snippet, whatever the layout between its tokens.
    private static bool Holds(string text, string snippet) =>
        GeneratedText.Compact(text).Contains(GeneratedText.Compact(snippet), StringComparison.Ordinal);

    private static void ReportsMember(Diagnostic[] reports, string member)
    {
        var report = Assert.Single(reports);
        Assert.Equal(DiagnosticSeverity.Error, report.Severity);
        Assert.EndsWith($" on 'global::Wire.D.{member}'", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Always on the base declaration is inherited by an override that carries none: the codec "
                        + "leaves the member out and so do the manifest and the schema's reading")]
    public void An_override_without_an_attribute_defers_to_the_base_declaration()
    {
        var (codec, listed, reports) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } public int Keep { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.Empty(reports);
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own"], listed("D"));
        Assert.Equal(["Keep"], listed("B"));
    }

    [Fact(DisplayName = "a Never on an override keeps a member the base declaration ignores Always, in the codec "
                        + "and in the manifest")]
    public void A_never_on_an_override_keeps_the_member()
    {
        var (codec, listed, reports) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override int X { get; set; }
            }
            """);

        Assert.Empty(reports);
        Assert.True(Writes(codec, "D", "X"));
        Assert.Equal(["X"], listed("D"));
        Assert.Empty(listed("B"));
    }

    [Fact(DisplayName = "an Always on an override leaves out a member the base declaration keeps, in the codec "
                        + "and in the manifest")]
    public void An_always_on_an_override_leaves_the_member_out()
    {
        var (codec, listed, reports) = Run("""
            public class B { public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [JsonIgnore] public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.Empty(reports);
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own"], listed("D"));
        Assert.Equal(["X"], listed("B"));
    }

    [Fact(DisplayName = "an attribute on the middle declaration of a three-level chain decides for the most "
                        + "derived one")]
    public void The_middle_declaration_decides_when_the_most_derived_has_none()
    {
        var (codec, listed, reports) = Run("""
            public class A { public virtual int X { get; set; } }
            public class B : A { [JsonIgnore] public override int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                public override int X { get; set; }
                public int Own { get; set; }
            }
            """);

        Assert.Empty(reports);
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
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
        var (codec, listed, reports) = Run($$"""
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D { {{attribute}} public int X { get; set; } public int Own { get; set; } }
            """, "Wire.HideAttribute");

        ReportsMember(reports, "X");
        Assert.True(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own", "X"], listed("D"));
    }

    [Theory(DisplayName = "a condition that is written decides: Always (the first field with the value is an alias) "
                          + "leaves the member out, Never keeps it, and an attribute with no condition means Always")]
    [InlineData("[Hide]", false)]
    [InlineData("[Hide(Cond.Always)]", false)]
    [InlineData("[Hide(Condition = Cond.Always)]", false)]
    [InlineData("[Hide(Cond.Never)]", true)]
    [InlineData("[Hide(Cond.WhenWritingNull)]", true)]
    [InlineData("[Hide(Cond.Always, Condition = Cond.Never)]", true)]
    [InlineData("[Hide(Cond.Never, Condition = Cond.Always)]", false)]
    public void A_written_condition_decides(string attribute, bool written)
    {
        var (codec, listed, reports) = Run($$"""
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D { {{attribute}} public int X { get; set; } public int Own { get; set; } }
            """, "Wire.HideAttribute");

        Assert.Empty(reports);
        Assert.Equal(written, Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(written ? ["Own", "X"] : ["Own"], listed("D"));
    }

    [Fact(DisplayName = "WhenWritingNull and WhenWritingDefault keep the member in the codec and in the manifest, and "
                        + "the write of the member is conditional while an unconditioned member's is not")]
    public void A_when_writing_condition_makes_the_write_conditional()
    {
        var (codec, listed, reports) = Run("""
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D
            {
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Name { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Def { get; set; }
                public int Own { get; set; }
            }
            """);
        var body = JsonLiteCodec.WriterBody(codec, "global::Wire.D");

        Assert.Empty(reports);
        Assert.True(Holds(body, "if (v.Name != null) { w.WritePropertyName(\"Name\");"));
        Assert.True(Holds(body, "if (!global::System.Collections.Generic.EqualityComparer<int>.Default"
            + ".Equals(v.Def, default(int))) { w.WritePropertyName(\"Def\");"));
        Assert.True(Holds(body, "w.WriteStartObject(); if (v.Name"));
        Assert.True(Holds(body, "} w.WritePropertyName(\"Own\");"));
        Assert.Equal(["Def", "Name", "Own"], listed("D"));
    }

    [Fact(DisplayName = "a property a more derived type hides with a method of the same name is left out of the "
                        + "derived type's codec, and the manifest of the derived type does not list it")]
    public void A_member_hidden_by_a_method_is_left_out_of_the_derived_type()
    {
        var (codec, listed, reports) = Run("""
            public class B { public int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B { public new string X() => ""; public int Own { get; set; } }
            """);

        Assert.Empty(reports);
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own"], listed("D"));
    }

    [Fact(DisplayName = "an unreadable Condition on an override defers to the base declaration's Always: the member "
                        + "is left out, and JSONLITE004 is still reported")]
    public void An_unreadable_condition_on_an_override_defers_to_the_base()
    {
        var (codec, listed, reports) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [Hide(Condition = null)] public override int X { get; set; }
                public int Own { get; set; }
            }
            """, "Wire.HideAttribute");

        ReportsMember(reports, "X");
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own"], listed("D"));
    }

    [Fact(DisplayName = "a numeric Condition no known field has, on an override, defers to the base declaration's "
                        + "Always: the member is left out, and JSONLITE004 is still reported")]
    public void An_unknown_numeric_condition_on_an_override_defers_to_the_base()
    {
        var (codec, listed, reports) = Run("""
            public class B { [JsonIgnore] public virtual int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B
            {
                [Hide(Condition = 77)] public override int X { get; set; }
                public int Own { get; set; }
            }
            """, "Wire.HideAttribute");

        ReportsMember(reports, "X");
        Assert.False(Writes(codec, "D", "X"));
        Assert.True(Writes(codec, "D", "Own"));
        Assert.Equal(["Own"], listed("D"));
    }

    [Fact(DisplayName = "a property a derived type hides with a new property is a slot of its own: the base's Always "
                        + "does not reach it")]
    public void A_hiding_property_starts_a_slot_of_its_own()
    {
        var (codec, listed, reports) = Run("""
            public class B { [JsonIgnore] public int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : B { public new int X { get; set; } }
            """);

        Assert.Empty(reports);
        Assert.True(Writes(codec, "D", "X"));
        Assert.Equal(["X"], listed("D"));
    }

    [Fact(DisplayName = "an ignore attribute on an interface property does not reach the class that implements it")]
    public void An_interface_declaration_is_no_declaration_of_the_slot()
    {
        var (codec, listed, reports) = Run("""
            public interface I { [JsonIgnore] int X { get; set; } }
            [Neemle.ApiLite.McpEnvelope]
            public sealed class D : I { public int X { get; set; } public int Own { get; set; } }
            """);

        Assert.Empty(reports);
        Assert.True(Writes(codec, "D", "X"));
        Assert.Equal(["Own", "X"], listed("D"));
    }

    private static Microsoft.CodeAnalysis.IPropertySymbol Property(string types, string type, string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SlotPolicyDirect", Prelude + types + "}", GeneratorCompileHarness.PlatformReferences());
        return compilation.GetTypeByMetadataName("Wire." + type)!.GetMembers(member)
            .OfType<Microsoft.CodeAnalysis.IPropertySymbol>().Single();
    }

    [Theory(DisplayName = "WireMembers.Ignore, the one reading the manifest, the analyzer and the schema share, "
                          + "says what the slot policy says")]
    [InlineData("public class B { [JsonIgnore] public virtual int X { get; set; } } "
        + "public sealed class D : B { public override int X { get; set; } }", "Always")]
    [InlineData("public class B { [JsonIgnore] public virtual int X { get; set; } } "
        + "public sealed class D : B { [JsonIgnore(Condition = JsonIgnoreCondition.Never)] "
        + "public override int X { get; set; } }", "None")]
    [InlineData("public class B { public virtual int X { get; set; } } "
        + "public sealed class D : B { [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] "
        + "public override int X { get; set; } }", "WhenWritingNull")]
    [InlineData("public class B { [JsonIgnore] public virtual int X { get; set; } } "
        + "public sealed class D : B { [Hide(Condition = null)] public override int X { get; set; } }",
        "Always")]
    [InlineData("public class B { public virtual int X { get; set; } } "
        + "public sealed class D : B { [Hide(Condition = null)] public override int X { get; set; } }",
        "None")]
    [InlineData("public class B { [JsonIgnore] public int X { get; set; } } "
        + "public sealed class D : B { public new int X { get; set; } }", "None")]
    public void The_shared_reading_follows_the_policy(string types, string expected) =>
        AssertReading(types, expected);

    [Theory(DisplayName = "WireMembers.Ignore says what the slot policy says of the arguments of an ignore attribute")]
    [InlineData("public sealed class D { [Hide(Cond.Alias)] public int X { get; set; } }", "Always")]
    [InlineData("public sealed class D { [Hide(Cond.Always, Condition = Cond.Never)] public int X { get; set; } }",
        "None")]
    [InlineData("public sealed class D { [Hide(Cond.Never, Condition = Cond.Always)] public int X { get; set; } }",
        "Always")]
    [InlineData("public sealed class D { [Hide(Condition = 77)] public int X { get; set; } }", "None")]
    [InlineData("public sealed class D { [Hide(Condition = Twin.Always)] public int X { get; set; } }", "None")]
    [InlineData("public sealed class D { [Hide(Condition = 1)] public int X { get; set; } }", "None")]
    public void The_shared_reading_follows_the_policy_of_attribute_arguments(string types, string expected) =>
        AssertReading(types, expected);

    private static void AssertReading(string types, string expected)
    {
        var names = ImmutableArray.CreateRange(
            WireMembers.DefaultIgnoreNames.Concat(new[] { "Wire.HideAttribute" }));

        var actual = WireMembers.Ignore(Property(types, "D", "X"), names, new SeenMembersCache());

        Assert.Equal(Enum.Parse<IgnoreKind>(expected), actual);
    }
}
