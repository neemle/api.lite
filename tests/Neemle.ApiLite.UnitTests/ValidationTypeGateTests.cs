using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-92 (APIL-72 L06): the type gate of the validation attribute registry. No strict attribute ships yet, so the
// tests inject a synthetic strict kind (a "Number" attribute that takes int and long) through the registry parameter of
// the reader and of the generator's refusal scan, next to the four real kinds, which stay silent.
[Trait("Layer", "Unit")]
public sealed class ValidationTypeGateTests
{
    private const string Id = "APILITE042";

    private const string SourcePath = "/proj/Probe.cs";

    private const string Source = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class NumberAttribute : Attribute { }

        public sealed class Body
        {
            [Number] public int Count { get; set; }
            [Number] public long Big { get; set; }
            [Number] public int? Maybe { get; set; }
            [Number] public long? BigMaybe { get; set; }
            [Number] public string Name { get; set; } = "";
            [Number] public string? Label { get; set; }
            [Number] public Guid? Owner { get; set; }
            [Number] public double Ratio { get; set; }
            [Number] public int[] Many { get; set; } = [];
            [Email] public int Mail { get; set; }
            [MinLength(2)] public int Short { get; set; }
            [Required] public object Loose { get; set; } = "";
        }

        public class Base { [Number] public virtual string Text { get; set; } = ""; }
        public class Derived : Base { public override string Text { get; set; } = ""; }
        public class FromLibrary : Lib.Origin { public override string Text { get; set; } = ""; }
        """;

    private const string Library = """
        using System;
        namespace Lib;

        public sealed class NumberAttribute : Attribute { }
        public class Origin { [Number] public virtual string Text { get; set; } = ""; }
        """;

    private static ValidationKind Number(
        bool strict = true, string metadataName = "Probe.NumberAttribute", string accepted = "int and long") => new(
        metadataName, "number", "number", "{Name} must be a number", strict,
        type => type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64, (_, _) => [])
    {
        AcceptedTypes = accepted,
    };

    private static CSharpCompilation Compile()
    {
        using var image = new MemoryStream();
        var library = GeneratorCompileHarness.Compile(
            "ValidationTypeGateLibrary", Library, GeneratorCompileHarness.ShippedReferences());
        var emitted = library.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return GeneratorCompileHarness.Compile(
            "ValidationTypeGate_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Source, path: SourcePath)],
            [.. GeneratorCompileHarness.ShippedReferences(), MetadataReference.CreateFromImage(image.ToArray())]);
    }

    private static INamedTypeSymbol Type(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName("Probe." + name)!;

    private static IPropertySymbol Property(Compilation compilation, string type, string name) =>
        Type(compilation, type).GetMembers(name).OfType<IPropertySymbol>().Single();

    private static string TextAt(Compilation compilation, Diagnostic diagnostic) =>
        compilation.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText()
            .ToString(diagnostic.Location.SourceSpan);

    private static int LineOf(Compilation compilation, string marker) =>
        compilation.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().Lines
            .Single(l => l.ToString().Contains(marker, Ordinal)).LineNumber;

    private static ValidationGenerator.RefusedRule[] Refusals(
        Compilation compilation, string type, ValidationKind kind) =>
        [.. ValidationFindings.Refusals(Type(compilation, type), compilation.Assembly, [kind])];

    public static TheoryData<string, bool> Members() => new()
    {
        { "Count", true },
        { "Big", true },
        { "Maybe", true },
        { "BigMaybe", true },
        { "Name", false },
        { "Label", false },
        { "Owner", false },
        { "Ratio", false },
        { "Many", false },
    };

    [Theory(DisplayName = "a strict kind gives a rule for a type it takes, or a Nullable of one, and none for another")]
    [MemberData(nameof(Members))]
    public void A_strict_kind_gives_a_rule_only_for_a_type_it_takes(string member, bool taken)
    {
        var property = Property(Compile(), "Body", member);

        Assert.Equal(taken ? ["number"] : [], ValidationRules.Read(property, true, [Number()]).Select(r => r.Kind));
    }

    [Theory(DisplayName = "a strict kind refuses exactly the members it gives no rule to")]
    [MemberData(nameof(Members))]
    public void A_strict_kind_refuses_the_members_it_gives_no_rule_to(string member, bool taken)
    {
        var property = Property(Compile(), "Body", member);

        Assert.Equal(!taken, ValidationRules.Refused(property, true, [Number()]).Any());
        Assert.Equal(!taken, ValidationRules.Refused(property, false, [Number()]).Any());
    }

    [Fact(DisplayName = "the type argument of a Nullable is what a strict kind is asked about")]
    public void A_strict_kind_is_asked_about_the_type_argument_of_a_nullable()
    {
        var compilation = Compile();
        var maybe = Property(compilation, "Body", "Maybe").Type;
        var owner = Property(compilation, "Body", "Owner").Type;
        var asked = new List<string>();
        var recording = Number() with
        {
            Accepts = type =>
            {
                asked.Add(type.ToDisplayString());
                return type.SpecialType == SpecialType.System_Int32;
            },
        };

        Assert.True(recording.Takes(maybe));
        Assert.Contains("int", asked);
        asked.Clear();

        Assert.False(recording.Takes(owner));
        Assert.Contains("System.Guid", asked);
    }

    [Fact(DisplayName = "a kind that is not strict is never given the type argument of a Nullable")]
    public void A_lenient_kind_is_not_given_the_type_argument_of_a_nullable()
    {
        var compilation = Compile();
        var maybe = Property(compilation, "Body", "Maybe");
        var lenient = Number(strict: false);

        Assert.False(lenient.Takes(maybe.Type));
        Assert.Empty(ValidationRules.Read(maybe, true, [lenient]));
        Assert.True(Number().Takes(maybe.Type));
    }

    [Fact(DisplayName = "a kind that is not strict is silent for a type it does not take")]
    public void A_lenient_kind_is_silent_for_a_type_it_does_not_take()
    {
        var compilation = Compile();
        var name = Property(compilation, "Body", "Name");
        var lenient = Number(strict: false);

        Assert.Empty(ValidationRules.Read(name, true, [lenient]));
        Assert.Empty(ValidationRules.Refused(name, true, [lenient]));
        Assert.Empty(Refusals(compilation, "Body", lenient));
    }

    [Fact(DisplayName = "the scan reports one refusal for each member a strict kind does not take, "
        + "in declaration order")]
    public void The_scan_reports_each_refused_member_once()
    {
        var compilation = Compile();

        var refusals = Refusals(compilation, "Body", Number());

        Assert.Equal(["Name", "Label", "Owner", "Ratio", "Many"], refusals.Select(r => r.Property));
        Assert.All(refusals, r => Assert.Equal("Number", r.Attribute));
        Assert.All(refusals, r => Assert.Equal("int and long", r.Accepted));
        Assert.Equal(["string", "string?", "Guid?", "double", "int[]"], refusals.Select(r => r.Type));
    }

    public static TheoryData<string, string> Whole() => new()
    {
        {
            "Name",
            "The [Number] on 'Name' cannot check a member of type 'string': it takes int and long. The rule is not "
            + "emitted. Give the member a type the attribute takes, or remove the attribute."
        },
        {
            "Owner",
            "The [Number] on 'Owner' cannot check a member of type 'Guid?': it takes int and long. The rule is not "
            + "emitted. Give the member a type the attribute takes, or remove the attribute."
        },
    };

    [Theory(DisplayName = "the whole text of APILITE042 is the attribute, the property, the member type, "
        + "the accepted types, then the fix")]
    [MemberData(nameof(Whole))]
    public void The_message_reads_in_one_order(string member, string message)
    {
        var compilation = Compile();
        var refusal = Refusals(compilation, "Body", Number()).Single(r => r.Property == member);

        var diagnostic = ValidationGenerator.Describe(refusal);

        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("ApiLite", diagnostic.Descriptor.Category);
        Assert.Equal(message, diagnostic.GetMessage());
    }

    [Fact(DisplayName = "the diagnostic is at the attribute, on the line of the member it is written on")]
    public void The_diagnostic_is_at_the_attribute()
    {
        var compilation = Compile();

        foreach (var refusal in Refusals(compilation, "Body", Number()))
        {
            var diagnostic = ValidationGenerator.Describe(refusal);

            Assert.Equal("Number", TextAt(compilation, diagnostic));
            Assert.Equal(
                LineOf(compilation, $" {refusal.Property} {{ get; set; }}"),
                diagnostic.Location.GetLineSpan().StartLinePosition.Line);
        }
    }

    [Fact(DisplayName = "a refusal on a member of a base type declared in source is reported once, "
        + "where it is declared")]
    public void A_base_member_in_source_is_reported_where_it_is_declared()
    {
        var compilation = Compile();
        var number = Number();

        var own = Assert.Single(Refusals(compilation, "Base", number));
        Assert.Equal("Text", own.Property);
        Assert.Equal("Number", TextAt(compilation, ValidationGenerator.Describe(own)));
        Assert.Empty(Refusals(compilation, "Derived", number));
        Assert.Empty(ValidationRules.Read(Property(compilation, "Derived", "Text"), true, [number]));
    }

    [Fact(DisplayName = "a refusal on a member of a base type from another assembly is reported at the "
        + "derived type")]
    public void A_base_member_from_a_library_is_reported_at_the_derived_type()
    {
        var compilation = Compile();

        var refusal = Assert.Single(Refusals(
            compilation, "FromLibrary", Number(metadataName: "Lib.NumberAttribute")));

        Assert.Equal("Origin.Text", refusal.Property);
        var diagnostic = ValidationGenerator.Describe(refusal);
        Assert.Equal("FromLibrary", TextAt(compilation, diagnostic));
        Assert.Equal(
            LineOf(compilation, "class FromLibrary"), diagnostic.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact(DisplayName = "the four registry kinds stay silent on a type they do not take")]
    public void The_four_existing_kinds_stay_silent()
    {
        var compilation = Compile();
        var body = Type(compilation, "Body");

        // APIL-95: [Minimum] and [Maximum] are the strict pair; the four before them are not.
        Assert.All(
            ValidationKinds.All.Where(kind => kind.Kind is not ("minimum" or "maximum" or "oneOf" or "pattern"
                or "minItems" or "maxItems" or "check" or "valid" or "url")),
            kind => Assert.False(kind.Strict));
        Assert.Equal(
            ["check", "maxItems", "maximum", "minItems", "minimum", "oneOf", "pattern", "url", "valid"],
            ValidationKinds.All.Where(kind => kind.Strict).Select(kind => kind.Kind).Order().ToArray());
        Assert.Equal(4, ValidationKinds.All.Count(kind => !kind.Strict));
        Assert.Empty(ValidationFindings.Refusals(body, compilation.Assembly, ValidationKinds.All));
        Assert.Empty(ValidationRules.Read(Property(compilation, "Body", "Mail"), true));
        Assert.Empty(ValidationRules.Read(Property(compilation, "Body", "Short"), true));
        Assert.Empty(ValidationRules.Read(Property(compilation, "Body", "Loose"), true));
    }

    private const string Header = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class NumberAttribute : Attribute { }

        """;

    private static GeneratorCompileHarness.Outcome Generate(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTypeGateRun_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Header + declarations, path: SourcePath)],
            GeneratorCompileHarness.ShippedReferences());
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator([.. ValidationKinds.All, Number()]));
    }

    [Fact(DisplayName = "a body whose only attribute is refused is one Error at the attribute and no validator")]
    public void A_refused_attribute_alone_is_one_error_and_no_validator()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Number] public string Name { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(run.Diagnostics, d => d.Id == Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("Number", TextAt(run.Output, diagnostic));
        Assert.DoesNotContain(run.Result.GeneratedTrees, t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", Ordinal));
    }

    [Fact(DisplayName = "a refused attribute is reported and the other rules of the type are still written")]
    public void A_refused_attribute_leaves_the_other_rules_of_the_type()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Required] public string Good { get; set; } = "";
                [Number] public string Refused { get; set; } = "";
            }
            """);

        Assert.Single(run.Diagnostics, d => d.Id == Id);
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        var generated = run.Text("ApiLite.Validators.g.cs");
        Assert.Contains("Good is required", generated, Ordinal);
        Assert.DoesNotContain("Refused", generated, Ordinal);
    }

    [Fact(DisplayName = "[Email] on an int still gives no validator and no diagnostic")]
    public void Email_on_an_int_is_still_silent()
    {
        const string declarations = """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed class Mismatched
            {
                [Email] public int Mail { get; set; }
                [MaxLength(3)] public long Big { get; set; }
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTypeGateSilent_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(declarations, path: SourcePath)],
            GeneratorCompileHarness.ShippedReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.False(ValidationGenerator.HasRules(compilation.GetTypeByMetadataName("Probe.Mismatched")!));
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == Id);
        Assert.DoesNotContain(run.Result.GeneratedTrees, t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", Ordinal));
    }

    private static string[] Lines(GeneratorCompileHarness.Outcome run, string id) =>
        [.. run.Diagnostics.Where(d => d.Id == id).Select(d =>
            run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().Lines
                [d.Location.GetLineSpan().StartLinePosition.Line].ToString().Trim())];

    [Fact(DisplayName = "a generic base used only with a type the kind takes gives no APILITE042")]
    public void Generic_base_closed_with_a_taken_type_is_silent()
    {
        var run = Generate("""
            public class Box<T> { [Number] public virtual T Value { get; set; } = default!; }
            public sealed class IntBox : Box<int> { }
            """);

        Assert.Empty(Lines(run, Id));
    }

    [Fact(DisplayName = "a generic base closed with a type the kind does not take is reported once, at the closed type")]
    public void Generic_base_closed_with_a_refused_type_is_reported_once()
    {
        var run = Generate("""
            public class Box<T> { [Number] public virtual T Value { get; set; } = default!; }
            public sealed class StrBox : Box<string> { }
            """);

        var line = Assert.Single(Lines(run, Id));
        Assert.Contains("class StrBox", line, Ordinal);
    }

    [Fact(DisplayName = "a generic base closed once with a taken and once with a refused type is reported for the refused one only")]
    public void Generic_base_closed_twice_is_reported_for_the_refused_closing_only()
    {
        var run = Generate("""
            public class Box<T> { [Number] public virtual T Value { get; set; } = default!; }
            public sealed class IntBox : Box<int> { }
            public sealed class StrBox : Box<string> { }
            """);

        Assert.Contains("class StrBox", Assert.Single(Lines(run, Id)), Ordinal);
    }

    [Fact(DisplayName = "a generic type that re-opens the base with its own type parameter is silent without a closed use")]
    public void An_open_derived_type_without_a_closed_use_is_silent()
    {
        var run = Generate("""
            public class Box<T> { [Number] public virtual T Value { get; set; } = default!; }
            public class Box2<U> : Box<U> { }
            """);

        Assert.Empty(Lines(run, Id));
    }

    [Fact(DisplayName = "an open type inside a container is silent at the declaration")]
    public void An_open_type_inside_a_container_is_silent_at_the_declaration()
    {
        var run = Generate("""
            public class Box<T>
            {
                [Number] public virtual T[] Items { get; set; } = [];
                [Number] public virtual System.Collections.Generic.List<T> Listed { get; set; } = [];
                [Number] public virtual T? Maybe { get; set; }
            }
            """);

        Assert.Empty(Lines(run, Id));
    }

    [Fact(DisplayName = "a generic wrapper that is not a Nullable is not unwrapped for a strict kind")]
    public void A_generic_wrapper_that_is_not_a_nullable_is_refused()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Number] public System.Collections.Generic.List<int> Items { get; set; } = [];
                [Number] public Lazy<int> Deferred { get; set; } = null!;
            }
            """);

        Assert.Equal(2, Lines(run, Id).Length);
    }

    [Fact(DisplayName = "one base in source and derived types give one report for each attribute, none doubled")]
    public void Base_with_two_derived_types_is_reported_once()
    {
        var run = Generate("""
            public class Base { [Number] public virtual string Text { get; set; } = ""; }
            public class D1 : Base { }
            public class D2 : Base { public override string Text { get; set; } = ""; }
            public class D3 : D2 { [Number] public override string Text { get; set; } = ""; }
            """);

        Assert.Equal(2, Lines(run, Id).Length);
    }

    [Fact(DisplayName = "a covariant override of a member the base declares with a type the kind takes is refused at the derived type")]
    public void A_covariant_override_to_a_type_the_kind_does_not_take_is_reported_at_the_derived_type()
    {
        const string declarations = """
            using System;
            namespace Probe;

            public sealed class PetAttribute : Attribute { }
            public class Animal { }
            public sealed class Dog : Animal { }
            public class Owner { [Pet] public virtual Animal Friend { get => new(); } }
            public sealed class DogOwner : Owner { public override Dog Friend { get => new(); } }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTypeGateCovariant_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(declarations, path: SourcePath)],
            GeneratorCompileHarness.ShippedReferences());
        var pet = new ValidationKind(
            "Probe.PetAttribute", "pet", "pet", "{Name} must be a pet", true,
            type => type.Name == "Animal", (_, _) => [])
        {
            AcceptedTypes = "Animal",
        };

        var owner = ValidationFindings.Refusals(Type(compilation, "Owner"), compilation.Assembly, [pet]);
        var dogOwner = ValidationFindings.Refusals(Type(compilation, "DogOwner"), compilation.Assembly, [pet]);

        Assert.Empty(owner);
        var refused = Assert.Single(dogOwner);
        Assert.Equal("Dog", refused.Type);
        Assert.Equal("Owner.Friend", refused.Property);
    }

    public static TheoryData<string, bool> OpenTypes() => new()
    {
        { "T", true },
        { "T[]", true },
        { "T[][]", true },
        { "List<T>", true },
        { "List<List<T[]>>", true },
        { "Dictionary<string, List<T>>", true },
        { "int", false },
        { "string", false },
        { "int[]", false },
        { "List<int>", false },
        { "Dictionary<string, List<int[]>>", false },
    };

    [Theory(DisplayName = "a type holds a type parameter when it is one, or an array of one, or has one at any depth of a type argument")]
    [MemberData(nameof(OpenTypes))]
    public void A_type_holds_a_type_parameter_at_any_depth(string type, bool open)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationTypeGateOpen_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(
                $"using System.Collections.Generic; namespace Probe; public class Box<T> {{ public {type} Value {{ get; set; }} = default!; }}",
                path: SourcePath)],
            GeneratorCompileHarness.ShippedReferences());
        var value = compilation.GetTypeByMetadataName("Probe.Box`1")!.GetMembers("Value").OfType<IPropertySymbol>().Single();

        Assert.Equal(open, ValidationRules.ContainsTypeParameter(value.Type));
    }
}
