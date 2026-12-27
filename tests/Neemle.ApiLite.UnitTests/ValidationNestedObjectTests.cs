using System.Reflection;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedObjectTests
{
    private const string Types = """
        public sealed class Address
        {
            [Required] public string? City { get; set; }
            [MaxLength(5)] public string? Zip { get; set; }
        }
        public sealed class Person
        {
            [Required] public string? Name { get; set; }
            [Valid] public Address? Address { get; set; }
            [MaxLength(3)] public string? Tail { get; set; }
        }
        public sealed class Reordered
        {
            [Valid] public Address? Address { get; set; }
            [Required] public string? Name { get; set; }
        }
        public sealed class Unmarked
        {
            [Required] public string? Name { get; set; }
            public Address? Address { get; set; }
        }
        public sealed class Custom
        {
            [Required(ErrorMessage = "{Field} is needed")] public string? City { get; set; }
            [MaxLength(3, ErrorMessage = "{Field}/{Name}/{Max}")] public string? Zip { get; set; }
        }
        public sealed class Holder { [Valid] public Custom? Custom { get; set; } }
        public sealed class Deep { [Valid] public Holder? Holder { get; set; } }
        public sealed class Maybe { [Valid] public Optional<Address> Address { get; set; } }
        public record Basis { [Required] public string? Id { get; set; } }
        public sealed record Heir : Basis { [MaxLength(2)] public string? Code { get; set; } }
        public sealed class Owner { [Valid] public Heir? Heir { get; set; } }
        public record Inherited { [Valid] public Address? Address { get; set; } }
        public sealed record Descendant : Inherited { [Required] public string? Name { get; set; } }
        public sealed record Positional([property: Valid] Address? Address, [property: Required] string? Name);
        public sealed class Shell { public sealed class Inner { [Required] public string? Id { get; set; } } }
        public sealed class Nester { [Valid] public Shell.Inner? Inner { get; set; } }
        """;

    private static readonly Lazy<Built> Fixture = new(() => Build(Types));

    private static readonly Lazy<Assembly> Loaded = new(() => Fixture.Value.Load());

    private static object Place(string city, string zip = "ok") => New(
        Loaded.Value, "Address", ("City", city), ("Zip", zip));

    private static object Person(string name, object? address, string tail = "t") => New(
        Loaded.Value, "Person", ("Name", name), ("Address", address), ("Tail", tail));

    [Fact(DisplayName = "[UC-025] the marker has no member: no message, no code, no constructor argument")]
    public void The_marker_has_no_member()
    {
        var type = new Neemle.ApiLite.Validation.ValidAttribute().GetType();

        Assert.Empty(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        var usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;
        Assert.Equal(AttributeTargets.Property | AttributeTargets.Parameter, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
        Assert.True(type.IsSealed);
    }

    [Fact(DisplayName = "[UC-025] a target of [Valid] has both overloads, and a type that is no target has one")]
    public void A_target_has_a_second_overload()
    {
        Assert.All(["Address", "Custom", "Holder", "Heir"], type => Assert.True(HasTwoArgument(Loaded.Value, type)));
        Assert.All(
            ["Person", "Reordered", "Unmarked", "Deep", "Maybe", "Owner", "Descendant"],
            type => Assert.False(HasTwoArgument(Loaded.Value, type)));
    }

    [Theory(DisplayName = "[UC-025] the first message in declaration order wins, nested call in the member position")]
    [InlineData("", "", "x", "Name is required")]
    [InlineData("n", "", "x", "City is required")]
    [InlineData("n", "c", "long", "Tail must be at most 3 characters")]
    [InlineData("n", "c", "x", null)]
    public void The_cascade_keeps_declaration_order(string name, string city, string tail, string? expected)
    {
        var address = Place(city.Length == 0 ? null! : city);

        Assert.Equal(expected, One(Loaded.Value, Person(name.Length == 0 ? null! : name, address, tail)));
    }

    [Fact(DisplayName = "[UC-025] a nested member declared first is refused before the members after it")]
    public void A_nested_member_declared_first_is_refused_first()
    {
        var reordered = New(Loaded.Value, "Reordered", ("Address", Place(null!)), ("Name", null));

        Assert.Equal("City is required", One(Loaded.Value, reordered));
    }

    [Fact(DisplayName = "[UC-025] the nested rules' own texts are used: {Name} keeps the nested C# property name")]
    public void The_default_texts_keep_the_nested_name()
    {
        Assert.Equal("Zip must be at most 5 characters", One(Loaded.Value, Person("n", Place("c", "toolong"))));
        Assert.Equal("Zip must be at most 5 characters", Two(Loaded.Value, Place("c", "toolong"), "address."));
    }

    [Fact(DisplayName = "[UC-025] {Field} of a nested rule is the prefix and the wire name, at every depth")]
    public void The_field_is_the_prefix_and_the_wire_name()
    {
        var custom = New(Loaded.Value, "Custom", ("City", null), ("Zip", "long"));
        var holder = New(Loaded.Value, "Holder", ("Custom", custom));
        var deep = New(Loaded.Value, "Deep", ("Holder", holder));

        Assert.Equal("holder.custom.city is needed", One(Loaded.Value, deep));
        Assert.Equal("custom.city is needed", One(Loaded.Value, holder));
        Assert.Equal("city is needed", One(Loaded.Value, custom));
        Assert.Equal("a.b.city is needed", Two(Loaded.Value, custom, "a.b."));
        custom.GetType().GetProperty("City")!.SetValue(custom, "c");
        Assert.Equal("holder.custom.zip/Zip/3", One(Loaded.Value, deep));
        Assert.Equal("zip/Zip/3", One(Loaded.Value, custom));
    }

    [Theory(DisplayName = "[UC-025] Validate(d) equals Validate(d, \"\") for every state of a target")]
    [InlineData(null, null)]
    [InlineData("c", "toolong")]
    [InlineData(null, "ok")]
    [InlineData("c", "ok")]
    public void The_one_argument_form_equals_the_empty_prefix(string? city, string? zip)
    {
        var custom = New(Loaded.Value, "Custom", ("City", city), ("Zip", zip));
        var address = New(Loaded.Value, "Address", ("City", city), ("Zip", zip));

        Assert.Equal(One(Loaded.Value, custom), Two(Loaded.Value, custom, ""));
        Assert.Equal(One(Loaded.Value, address), Two(Loaded.Value, address, ""));
    }

    [Fact(DisplayName = "[UC-025] a nested object without [Valid] is not checked and says nothing")]
    public void A_nested_object_without_the_marker_is_not_checked()
    {
        var unmarked = New(Loaded.Value, "Unmarked", ("Name", "n"), ("Address", Place(null!, "toolong")));

        Assert.Null(One(Loaded.Value, unmarked));
        Assert.Empty(Fixture.Value.Run.Diagnostics);
    }

    [Fact(DisplayName = "[UC-025] a null nested object is skipped")]
    public void A_null_nested_object_is_skipped()
    {
        Assert.Null(One(Loaded.Value, Person("n", null)));
        Assert.Equal("Name is required", One(Loaded.Value, Person(null!, null)));
    }

    [Theory(DisplayName = "[UC-025] an Optional nested object: absent and null skip, a present invalid one refuses")]
    [InlineData("absent", null)]
    [InlineData("null", null)]
    [InlineData("invalid", "City is required")]
    [InlineData("valid", null)]
    public void An_optional_nested_object_goes_through_the_presence_helper(string state, string? expected)
    {
        var wrapped = state switch
        {
            "absent" => Wrap(Loaded.Value, "Address", null, present: false),
            "null" => Wrap(Loaded.Value, "Address", null),
            "invalid" => Wrap(Loaded.Value, "Address", Place(null!)),
            _ => Wrap(Loaded.Value, "Address", Place("c")),
        };
        var maybe = New(Loaded.Value, "Maybe", ("Address", wrapped));

        Assert.Equal(expected, One(Loaded.Value, maybe));
    }

    [Fact(DisplayName = "[UC-025] the nested type inherited rules are checked, and so is a member the outer inherits")]
    public void Inherited_rules_are_part_of_the_cascade()
    {
        var heir = New(Loaded.Value, "Heir", ("Id", null), ("Code", "ab"));
        var owner = New(Loaded.Value, "Owner", ("Heir", heir));
        var descendant = New(Loaded.Value, "Descendant", ("Name", "n"), ("Address", Place(null!)));

        Assert.Equal("Id is required", One(Loaded.Value, owner));
        Assert.Equal("City is required", One(Loaded.Value, descendant));
    }

    [Fact(DisplayName = "[UC-025] a record property target and a class nested in a class are cascaded")]
    public void A_positional_record_and_a_nested_class_are_cascaded()
    {
        var positional = Activator.CreateInstance(Loaded.Value.GetType("Probe.Positional")!, Place(null!), "n")!;

        Assert.Equal("City is required", One(Loaded.Value, positional));
        var inner = Activator.CreateInstance(Loaded.Value.GetType("Probe.Shell+Inner")!);
        Assert.Equal("Id is required", One(Loaded.Value, New(Loaded.Value, "Nester", ("Inner", inner))));
    }

    [Fact(DisplayName = "[UC-025] the single-argument form writes the literal prefix, the second form joins the path")]
    public void The_generated_shape_is_pinned()
    {
        var text = GeneratorCompileHarness.Flat(Fixture.Value.Text);

        Assert.Contains("Validate(__valid, \"custom.\")", text, Ordinal);
        Assert.Contains("Validate(__valid, PathHole)", text, Ordinal);
        Assert.Contains("Replace(PathHole, path + \"custom.\")", text, Ordinal);
        Assert.DoesNotContain("\\u0001", text, Ordinal);
        Assert.Contains("d.Custom is { } __valid", text, Ordinal);
        Assert.Contains("return path + \"city\" + \" is needed\";", text, Ordinal);
        Assert.Contains("string path)", text, Ordinal);
    }
}
