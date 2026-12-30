using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): ApiParams.Read turns the attribute on a parameter symbol into the model, and the two
// type-keyed keys (ValuesFrom, NumbersFrom) read what they name from the symbol: every kind of member, every
// underlying type, and the keys written with a type that is not a named type or with nothing.
[Trait("Layer", "Unit")]
public sealed class ApiParamsReadTests
{
    private const string Source = """
        using System;
        using Neemle.ApiLite;
        namespace R
        {
            public enum Plain { B = 2, A = 1 }
            [Flags] public enum Bits { A = 1, B = 2 }
            public enum Alias { A = 1, B = 1 }
            public enum Empty { }
            public enum S8 : sbyte { Neg = -1, Pos = 1 }
            public enum S16 : short { Neg = -1, Pos = 1 }
            public enum S64 : long { Neg = -1, Pos = 1 }
            public enum U8 : byte { Big = 2, Small = 1 }
            public enum U16 : ushort { Big = 2, Small = 1 }
            public enum U32 : uint { Big = 2, Small = 1 }
            public enum U64 : ulong { Big = 18446744073709551615, Small = 1 }
            public class Nums
            {
                public const sbyte A8 = -1;
                public const byte B8 = 2;
                public const short C16 = -3;
                public const ushort D16 = 4;
                public const int E32 = -5;
                public const uint F32 = 6;
                public const long G64 = -7;
                public const ulong H64 = 8;
                public const double Ratio = 1.5;
                public const string Label = "x";
                public static readonly int Computed = 4;
                public int Instance;
                public static int Prop => 1;
                public int Both { get; set; }
                public static void Run() { }
                public static void Run(int again) { }
                public Nums() { }
                public event Action Changed { add { } remove { } }
                public class Inner { }
            }
            public class C
            {
                public void M(
                    [ApiParam("d", ValuesFrom = typeof(Plain))] string a,
                    [ApiParam("d", ValuesFrom = typeof(int[]))] string b,
                    [ApiParam("d", ValuesFrom = null)] string c,
                    [ApiParam("d", ValuesFrom = typeof(Bits))] string d,
                    [ApiParam("d", ValuesFrom = typeof(Alias))] string e,
                    [ApiParam("d", ValuesFrom = typeof(Empty))] string f,
                    [ApiParam("d", ValuesFrom = typeof(string))] string g,
                    [ApiParam("d", NumbersFrom = typeof(Nums))] string h,
                    [ApiParam("d", NumbersFrom = typeof(int[]))] string i,
                    [ApiParam("d", NumbersFrom = null)] string j,
                    [ApiParam("d", Values = new[] { "x", null! }, MinLength = 1, MaxLength = 2)] string k,
                    [ApiParam("d", Minimum = 1.5, Maximum = 9, Format = "uuid", Single = true)] string l,
                    [ApiParam("d", Single = false, MinLength = 0)] string q,
                    [ApiParam(null!)] string r,
                    [ApiParam("d", Values = new string[0], Format = null)] string m,
                    [ApiParam(5, Values = 5, MinLength = "x", MaxLength = "y", Minimum = "z", Maximum = "w", Format = 5,
                        Single = 1)] string p,
                    [ApiParam("a {{ b")] string s1,
                    [ApiParam("abc{")] string s2,
                    [ApiParam("plain", NumbersFrom = typeof(Nums))] string s3,
                    [ApiParam("{{ {values}", ValuesFrom = typeof(Plain), NumbersFrom = typeof(Nums))] string s4,
                    [ApiParam("{x} here")] string s5,
                    [ApiParam("{ }", NumbersFrom = typeof(Nums))] string s6,
                    string n,
                    [ApiParam] string o) { }
            }
        }
        """;

    private static readonly GeneratorCompileHarness.Uncompilable WrongTypes = new(
        "parameter p writes every key of [ApiParam] with a value of the wrong type",
        "CS0029 Cannot implicitly convert type 'int' to 'string[]'",
        "CS0029 Cannot implicitly convert type 'string' to 'int'",
        "CS0029 Cannot implicitly convert type 'string' to 'double'",
        "CS0029 Cannot implicitly convert type 'int' to 'string'",
        "CS0029 Cannot implicitly convert type 'int' to 'bool'",
        "CS1503 Argument 1: cannot convert from 'int' to 'string'");

    private static readonly Lazy<IMethodSymbol> Method = new(() =>
    {
        var references = GeneratorCompileHarness.ShippedReferences();
        var compilation = GeneratorCompileHarness.Compile(
            "ApiParamsRead", Source, references, doesNotCompile: WrongTypes);
        return compilation.GetTypeByMetadataName("R.C")!.GetMembers("M").OfType<IMethodSymbol>().Single();
    });

    private static ApiParamDoc? Doc(string name) => ApiParams.Read(Method.Value.Parameters.Single(p => p.Name == name));

    private static ApiParamVocabulary Vocabulary(string name) => Doc(name)!.ValuesFrom!;

    private static ApiParamNumbers Numbers(string name) => Doc(name)!.NumbersFrom!;

    [Fact(DisplayName = "a parameter with no attribute has no declaration")]
    public void No_attribute_no_declaration() => Assert.Null(Doc("n"));

    [Fact(DisplayName = "an enum named by ValuesFrom publishes its members in the order of their values")]
    public void A_plain_enum_is_a_vocabulary()
    {
        var vocabulary = Vocabulary("a");

        Assert.True(vocabulary.IsEnum);
        Assert.False(vocabulary.IsFlags);
        Assert.False(vocabulary.HasAliases);
        Assert.Equal(["A", "B"], vocabulary.Members);
        Assert.Equal("R.Plain", vocabulary.TypeName);
    }

    [Fact(DisplayName = "a flags enum, an enum with aliases, an empty enum and a class are read as what they are")]
    public void The_kinds_of_a_named_type_are_read()
    {
        Assert.True(Vocabulary("d").IsFlags);
        Assert.True(Vocabulary("e").HasAliases);
        Assert.True(Vocabulary("f").Members.IsDefaultOrEmpty);
        Assert.False(Vocabulary("g").IsEnum);
        Assert.Empty(Vocabulary("g").Members);
    }

    [Fact(DisplayName = "ValuesFrom written with an array type or with null is a vocabulary that has no members")]
    public void An_unnamed_type_is_an_empty_vocabulary()
    {
        Assert.Equal(("int[]", false), (Vocabulary("b").TypeName, Vocabulary("b").IsEnum));
        Assert.Equal(("", false), (Vocabulary("c").TypeName, Vocabulary("c").IsEnum));
        Assert.True(Vocabulary("b").Members.IsDefaultOrEmpty && Vocabulary("c").Members.IsDefaultOrEmpty);
    }

    [Theory(DisplayName = "an enum of any underlying type sorts its members by value, a negative value after the "
                          + "positive ones (it is stored unsigned)")]
    [InlineData("S8", "Pos,Neg")]
    [InlineData("S16", "Pos,Neg")]
    [InlineData("S64", "Pos,Neg")]
    [InlineData("U8", "Small,Big")]
    [InlineData("U16", "Small,Big")]
    [InlineData("U32", "Small,Big")]
    [InlineData("U64", "Small,Big")]
    public void Members_sort_by_value(string type, string expected)
    {
        var source = Source.Replace("typeof(Plain)", $"typeof({type})");
        var references = GeneratorCompileHarness.ShippedReferences();
        var compilation = GeneratorCompileHarness.Compile(
            "Sorted", source, references, doesNotCompile: WrongTypes);
        var parameter = compilation.GetTypeByMetadataName("R.C")!.GetMembers("M").OfType<IMethodSymbol>().Single()
            .Parameters[0];

        Assert.Equal(expected, string.Join(",", ApiParams.Read(parameter)!.ValuesFrom!.Members));
    }

    [Fact(DisplayName = "NumbersFrom reads every member kind it can render or name: constants of each whole type, a "
                        + "double, a string, a static field, an instance field, a property, a method")]
    public void The_members_of_a_numbers_type_are_read()
    {
        var numbers = Numbers("h");
        string Text(string name) => numbers.Find(name)!.Text ?? "(none)";

        Assert.Equal(["-1", "2", "-3", "4", "-5", "6", "-7", "8"],
            new[] { "A8", "B8", "C16", "D16", "E32", "F32", "G64", "H64" }.Select(Text));
        Assert.Equal("(none)", Text("Ratio"));
        Assert.Equal("(none)", Text("Label"));
        Assert.True(numbers.Find("A8")!.IsConstant);
        Assert.False(numbers.Find("Computed")!.IsConstant);
        Assert.Equal("a static field", numbers.Find("Computed")!.Kind);
        Assert.Equal("an instance field", numbers.Find("Instance")!.Kind);
        Assert.Equal("a property", numbers.Find("Prop")!.Kind);
        Assert.Equal("a method", numbers.Find("Run")!.Kind);
        Assert.Null(numbers.Find("Changed"));
        Assert.Null(numbers.Find("Inner"));
    }

    [Fact(DisplayName = "NumbersFrom written with an array type or with null names no type and no member")]
    public void An_unnamed_numbers_type_has_no_members()
    {
        Assert.Equal("int[]", Numbers("i").TypeName);
        Assert.Empty(Numbers("i").Members);
        Assert.Equal("", Numbers("j").TypeName);
        Assert.Equal("R.Nums", Numbers("h").TypeName);
        Assert.StartsWith("it declares these whole-number constants: A8, B8", Numbers("h").Renderable());
        Assert.Equal("it declares no whole-number constant at all", Numbers("i").Renderable());
    }

    [Fact(DisplayName = "the other keys are read as written: values (a null element is empty), lengths, bounds, "
                        + "format and single")]
    public void The_plain_keys_are_read()
    {
        var k = Doc("k")!;
        var l = Doc("l")!;
        var m = Doc("m")!;

        Assert.Equal(["x", ""], k.Values);
        Assert.Equal((1, 2), (k.MinLength, k.MaxLength));
        Assert.Equal((1.5, 9d, "uuid", true), (l.Minimum, l.Maximum, l.Format, l.Single));
        Assert.True(m.Values.IsDefaultOrEmpty);
        Assert.Null(m.MinLength);
        Assert.Null(m.Format);
        Assert.Equal("d", k.Description);
        Assert.Equal("", Doc("o")!.Description);
    }

    [Fact(DisplayName = "a doubled brace is one literal brace, and a description that renders what it must is a "
                        + "description with no error")]
    public void A_doubled_brace_is_a_brace()
    {
        Assert.Equal(("a { b", null), (Doc("s1")!.Description, Doc("s1")!.DescriptionError));
        Assert.Equal("{ A|B", Doc("s4")!.Description);
        Assert.True(Doc("s4")!.RendersVocabulary);
    }

    [Theory(DisplayName = "a description that cannot be rendered says why: a brace never closed, a number source "
                          + "nothing renders (with or without a placeholder), an unnamed placeholder")]
    [InlineData("s2", "is never closed")]
    [InlineData("s3", "renders no constant from it")]
    [InlineData("s4", "renders no constant from it")]
    [InlineData("s5", "names no vocabulary")]
    [InlineData("s6", "names nothing")]
    public void An_unrenderable_description_is_refused(string name, string reason) =>
        Assert.Contains(reason, Doc(name)!.DescriptionError);

    [Fact(DisplayName = "a refusal names the constants a number source declares only when the declaration has one")]
    public void A_refusal_names_the_number_source()
    {
        Assert.Contains("it declares these whole-number constants: A8", Doc("s6")!.DescriptionError);
        Assert.DoesNotContain("whole-number constants", Doc("s5")!.DescriptionError);
    }

    [Fact(DisplayName = "an attribute whose named arguments have other types than the real one's is read without "
                        + "taking them: nothing is a length, a bound, a format or a flag, and an unknown key "
                        + "says nothing")]
    public void Arguments_of_other_types_are_not_taken()
    {
        const string loose = """
            using System;
            namespace Neemle.ApiLite
            {
                [AttributeUsage(AttributeTargets.All)]
                public sealed class ApiParamAttribute : Attribute
                {
                    public ApiParamAttribute(object description) { }
                    public object? MinLength { get; set; }
                    public object? MaxLength { get; set; }
                    public object? Minimum { get; set; }
                    public object? Maximum { get; set; }
                    public object? Format { get; set; }
                    public object? Single { get; set; }
                    public object? Unknown { get; set; }
                }
            }
            public class C
            {
                public void M([Neemle.ApiLite.ApiParam(7, MinLength = "a", MaxLength = "b", Minimum = "c",
                    Maximum = "d", Format = 3, Single = "s", Unknown = 1)] string p) { }
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "Loose", loose, GeneratorCompileHarness.PlatformReferences());
        var parameter = compilation.GetTypeByMetadataName("C")!.GetMembers("M").OfType<IMethodSymbol>().Single()
            .Parameters.Single();

        var doc = ApiParams.Read(parameter)!;

        Assert.Equal("", doc.Description);
        Assert.False(doc.HasConstraint);
        Assert.Null(doc.Format);
        Assert.True(doc.Values.IsDefaultOrEmpty);
    }

    [Fact(DisplayName = "a key written with a value of the wrong type (a build error elsewhere) is ignored, not read")]
    public void A_value_of_the_wrong_type_is_ignored()
    {
        var p = Doc("p")!;

        Assert.Equal("", p.Description);
        Assert.True(p.Values.IsDefaultOrEmpty);
        Assert.Null(p.MinLength);
        Assert.Null(p.MaxLength);
        Assert.Null(p.Minimum);
        Assert.Null(p.Maximum);
        Assert.Null(p.Format);
        Assert.False(p.Single);
    }
}
