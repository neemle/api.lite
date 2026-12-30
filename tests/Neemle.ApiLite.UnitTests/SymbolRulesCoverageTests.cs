using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the rules the generators ask of a symbol one at a time, called on symbols of a
// compiled source: the name of a type that does not resolve, the base a type has, what an attribute's class and an enum
// constant make of a condition, and which getters the generated code can call.
[Trait("Layer", "Unit")]
public sealed class SymbolRulesCoverageTests
{
    private const string Source = """
        using System;
        namespace S
        {
            public interface IFace { }
            public class Plain { }
            public struct Value { }
            public class Derived : Plain { }
            public class Box<T> { }
            public class Closed : Box<int> { }
            public enum Cond
            {
                Always = 0, WhenWritingNull = 0, Never = 1, Alias = 1, WhenWritingDefault = 2, Other = 9
            }
            public class Fields
            {
                public const string Always = null;
                public static readonly int Never = 4;
                public const int WhenWritingNull = 5;
                public int Instance;
                public int Prop { get; set; }
            }
            public class Getters
            {
                public int Pub { get; set; }
                public int Internal { internal get; set; }
                public int ProtectedInternal { protected internal get; set; }
                public int Protected { protected get; set; }
                public int Private { private get; set; }
                public int SetOnly { set { } }
            }
            [Obsolete] public class Resolved { }
        }
        """;

    private static readonly Lazy<CSharpCompilation> Compiled = new(() =>
        GeneratorCompileHarness.Compile("SymbolRules", Source, GeneratorCompileHarness.PlatformReferences()));

    private static INamedTypeSymbol Type(string name) => Compiled.Value.GetTypeByMetadataName("S." + name)!;

    [Fact(DisplayName = "a type that does not resolve is named by what it is called: it has no namespace to walk")]
    public void An_unresolved_type_has_its_own_name()
    {
        var missing = Compiled.Value.CreateErrorTypeSymbol(null, "Missing", 0);

        Assert.Equal("Missing", SymbolNames.MetadataName(missing));
        Assert.Equal("Missing", SymbolNames.CodecName(missing));
    }

    [Theory(DisplayName = "the base a type had is the metadata name of its base definition, and nothing for an "
                          + "interface, an object base or a value type")]
    [InlineData("IFace", "")]
    [InlineData("Plain", "")]
    [InlineData("Value", "")]
    [InlineData("Derived", "S.Plain")]
    [InlineData("Closed", "S.Box`1")]
    public void The_base_of_a_type(string type, string expected) =>
        Assert.Equal(expected, SeenMembers.BaseOf(Type(type)));

    [Fact(DisplayName = "the name of an attribute's class is its metadata name, once per class, and nothing for a "
                        + "class that does not resolve")]
    public void An_attribute_class_is_named_once()
    {
        var cache = new SeenMembersCache();
        var resolved = Type("Resolved").GetAttributes().Single();
        var unresolved = GeneratorCompileHarness.Compile(
                "Unresolved", "[Missing] public class U { }", GeneratorCompileHarness.PlatformReferences(),
                doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                    "the class carries an attribute that does not resolve",
                    "CS0246 The type or namespace name 'Missing' could not be found",
                    "CS0246 The type or namespace name 'MissingAttribute' could not be found"))
            .GetTypeByMetadataName("U")!.GetAttributes().Single();

        Assert.Equal("System.ObsoleteAttribute", cache.NameOf(resolved));
        Assert.Equal("System.ObsoleteAttribute", cache.NameOf(resolved));
        Assert.Null(cache.NameOf(unresolved));
    }

    [Fact(DisplayName = "an attribute's class has a display, simple and metadata name, and no class has none: an "
                        + "unresolved class is an error type, which is not a class either")]
    public void The_names_of_an_attribute_class()
    {
        var attribute = Type("Resolved").GetAttributes().Single();

        Assert.Equal("System.ObsoleteAttribute", attribute.ClassName());
        Assert.Equal("ObsoleteAttribute", attribute.ClassSimpleName());
        Assert.Equal("System.ObsoleteAttribute", attribute.MetadataClassName());
        Assert.Same(attribute.AttributeClass, attribute.ResolvedClass());
        Assert.Null(AttributeNames.DisplayName(null));
        Assert.Null(AttributeNames.SimpleName(null));
        Assert.Null(AttributeNames.MetadataName(null));
        Assert.Null(AttributeNames.Resolved(null));
        Assert.Null(AttributeNames.Resolved(Compiled.Value.CreateErrorTypeSymbol(null, "Missing", 0)));
        Assert.Null(new SeenMembersCache().NameOf((INamedTypeSymbol?)null));
        Assert.Null(new SeenMembersCache().NameOf(Compiled.Value.CreateErrorTypeSymbol(null, "Missing", 0)));
    }

    [Fact(DisplayName = "a condition constant is the kind of the FIRST field with a known name that has its value: "
                        + "an alias declared later and a field with another name do not change it")]
    public void A_condition_constant_is_read_from_its_first_named_field()
    {
        var cache = new SeenMembersCache();
        var cond = Type("Cond");

        Assert.Equal(IgnoreKind.Always, cache.KindOf(cond, 0));
        Assert.Equal(IgnoreKind.None, cache.KindOf(cond, 1));
        Assert.Equal(IgnoreKind.WhenWritingDefault, cache.KindOf(cond, 2));
        Assert.Null(cache.KindOf(cond, 9));
        Assert.Null(cache.KindOf(cond, 7));
    }

    [Fact(DisplayName = "only a constant field with a name json.lite knows is a condition: a null constant, a "
                        + "static field, an instance field and a property are not")]
    public void Only_constant_fields_are_conditions()
    {
        var cache = new SeenMembersCache();
        var fields = Type("Fields");

        Assert.Equal(IgnoreKind.WhenWritingNull, cache.KindOf(fields, 5));
        Assert.Null(cache.KindOf(fields, 4));
        Assert.Null(cache.KindOf(fields, "x"));
    }

    [Theory(DisplayName = "a getter the generated code can call is a public one, or an internal one of a type "
                          + "declared in this compilation; a protected, private or missing one is not")]
    [InlineData("Pub", true)]
    [InlineData("Internal", true)]
    [InlineData("ProtectedInternal", true)]
    [InlineData("Protected", false)]
    [InlineData("Private", false)]
    [InlineData("SetOnly", false)]
    public void A_reachable_getter(string property, bool reachable) =>
        Assert.Equal(reachable, WireMembers.GetterReachable(
            Type("Getters").GetMembers(property).OfType<IPropertySymbol>().Single()));

    [Theory(DisplayName = "an internal getter of a type read from another assembly is out of reach, a public one is "
                          + "not")]
    [InlineData("Pub", true)]
    [InlineData("Internal", false)]
    [InlineData("ProtectedInternal", false)]
    public void A_getter_of_another_assembly(string property, bool reachable)
    {
        var consumer = GeneratorCompileHarness.Compile(
            "Consumer", "public class C { }",
            [.. GeneratorCompileHarness.PlatformReferences(), GeneratorCompileHarness.ImageReference(Compiled.Value)]);
        var type = consumer.GetTypeByMetadataName("S.Getters")!;

        Assert.Equal(
            reachable, WireMembers.GetterReachable(type.GetMembers(property).OfType<IPropertySymbol>().Single()));
    }
}
