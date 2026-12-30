using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-113 (APIL-72 L19, OQ-018): a rule on an Optional<T> or a Clearable<T> member runs on the inner value, and only
// when the wrapper holds one. Absent (Optional) and Unchanged (Clearable), an explicit null (Optional) and Cleared
// (Clearable) skip every rule; [Required] on a wrapper still adds no rule. The decision table of the helper
// (ValidationEmit.Guarded) is run below on compiled validators, for the four rules that exist, and for the wrapper
// members the four cannot take (Clearable<int>), through a synthetic strict kind injected through the registry
// parameter, as the type gate tests do.
[Trait("Layer", "Unit")]
public sealed class ValidationOptionalClearableTests
{
    private const string Namespace = "Neemle.ApiLite.Validation.";

    // ------------------------------------------------------------------------------------------------------------
    // The table: member shape x state, for [Required], [Email], [MinLength(3)] and [MaxLength(3)].
    // ------------------------------------------------------------------------------------------------------------

    private static readonly (string Name, string Type)[] Shapes =
    [
        ("Text", "string?"),
        ("Number", "int?"),
        ("Optional", "Optional<string>"),
        ("Clearable", "Clearable<int>"),
    ];

    private static readonly (string Name, string Attribute)[] Kinds =
    [
        ("Required", "[Required]"),
        ("Email", "[Email]"),
        ("Min", "[MinLength(3)]"),
        ("Max", "[MaxLength(3)]"),
    ];

    private static readonly string[] States = ["absent", "null", "invalid", "valid"];

    private static readonly Lazy<Assembly> Table = new(() =>
    {
        var classes = string.Concat(Kinds.SelectMany(kind => Shapes.Select(shape =>
            $"public sealed class {kind.Name}_{shape.Name} {{ {kind.Attribute} public {shape.Type} V {{ get; set; }} }}\n")));
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationOptionalClearableTable",
            "using Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n" + classes,
            GeneratorCompileHarness.PlatformReferences());
        return GeneratorCompileHarness.EmitAndLoad(GeneratorCompileHarness.Run(compilation, new ValidationGenerator()));
    });

    // What a member of the shape holds in the state, for the kind. Absent and Unchanged are the default of the type; a
    // plain member has no absent state of its own, so it is null in both of the first two.
    private static object? Value(string kind, string shape, string state)
    {
        var invalid = kind switch { "Required" => " ", "Email" => "abc", "Min" => "ab", _ => "abcd" };
        var valid = kind switch { "Required" => "ok", "Email" => "a@b.c", "Min" => "abc", _ => "abc" };
        return (shape, state) switch
        {
            ("Text", "absent" or "null") => null,
            ("Text", "invalid") => invalid,
            ("Text", _) => valid,
            ("Number", "absent" or "null") => null,
            ("Number", "invalid") => 0,
            ("Number", _) => 5,
            ("Optional", "absent") => Optional<string>.Absent,
            ("Optional", "null") => Optional<string>.Of(null),
            ("Optional", "invalid") => Optional<string>.Of(invalid),
            ("Optional", _) => Optional<string>.Of(valid),
            (_, "absent") => Clearable<int>.Unchanged,
            (_, "null") => Clearable<int>.Cleared,
            (_, "invalid") => Clearable<int>.Of(0),
            _ => Clearable<int>.Of(5),
        };
    }

    // The member has a rule in this cell of the table: [Required] reads a string and a number, never a wrapper; the
    // other three read a string, and an Optional<string> by its string; none of them reads a number.
    private static bool HasRule(string kind, string shape) => shape switch
    {
        "Text" => true,
        "Number" => kind == "Required",
        "Optional" => kind != "Required",
        _ => false,
    };

    // The table itself: the text the validator answers with, null when it accepts.
    private static string? Expected(string kind, string shape, string state)
    {
        if (!HasRule(kind, shape)) return null;
        var text = kind switch
        {
            "Required" => "V is required",
            "Email" => "V must be a valid email",
            "Min" => "V must be at least 3 characters",
            _ => "V must be at most 3 characters",
        };
        // A plain member is checked in every state, null included: [Required] and [MinLength] refuse a null, [Email]
        // and [MaxLength] let it pass. A wrapper is checked only when it holds a value (and the value is not null).
        var checkedWhenAbsent = shape != "Optional" && kind is "Required" or "Min";
        return state switch
        {
            "absent" or "null" => checkedWhenAbsent ? text : null,
            "invalid" => text,
            _ => null,
        };
    }

    public static TheoryData<string, string, string> Cells()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var kind in Kinds)
            foreach (var shape in Shapes)
                foreach (var state in States)
                    data.Add(kind.Name, shape.Name, state);
        return data;
    }

    public static TheoryData<string, string> Pairs()
    {
        var data = new TheoryData<string, string>();
        foreach (var kind in Kinds)
            foreach (var shape in Shapes)
                data.Add(kind.Name, shape.Name);
        return data;
    }

    private static MethodInfo? Overload(Assembly assembly, Type type) =>
        assembly.GetType(Namespace + "GeneratedValidation")?.GetMethod("Validate", [type]);

    [Theory(DisplayName = "the decision table: a wrapper is checked on its inner value only when it holds one")]
    [MemberData(nameof(Cells))]
    public void The_decision_table(string kind, string shape, string state)
    {
        var assembly = Table.Value;
        var type = assembly.GetType($"Probe.{kind}_{shape}")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("V")!.SetValue(body, Value(kind, shape, state));

        var answer = Overload(assembly, type) is { } validate ? (string?)validate.Invoke(null, [body]) : null;

        Assert.Equal(Expected(kind, shape, state), answer);
    }

    [Theory(DisplayName = "a cell of the table with no rule has no validator at all, and every other cell has one")]
    [MemberData(nameof(Pairs))]
    public void A_cell_has_a_validator_exactly_when_it_has_a_rule(string kind, string shape)
    {
        var assembly = Table.Value;
        var type = assembly.GetType($"Probe.{kind}_{shape}")!;

        Assert.Equal(HasRule(kind, shape), Overload(assembly, type) is not null);
    }

    [Theory(DisplayName = "[Required] on an Optional<T> or a Clearable<T> still adds no rule, whatever T is")]
    [InlineData("Optional<string>")]
    [InlineData("Optional<int>")]
    [InlineData("Optional<int?>")]
    [InlineData("Optional<bool?>")]
    [InlineData("Optional<System.Guid>")]
    [InlineData("Clearable<int>")]
    [InlineData("Clearable<System.Guid>")]
    public void Required_on_a_wrapper_adds_no_rule(string type)
    {
        var compilation = Compile($"public sealed class Body {{ [Required] public {type} V {{ get; set; }} }}");
        var property = Property(compilation, "Body", "V");

        Assert.Empty(ValidationRules.Read(property, true));
        Assert.Empty(ValidationRules.Refused(property, true, ValidationKinds.All));
        Assert.False(ValidationGenerator.HasRules(Type(compilation, "Body")));
        Assert.False(ValidationGenerator.HasValidator(Type(compilation, "Body")));
    }

    [Theory(DisplayName = "the three string rules read an Optional<string> by its string and give the rule its presence")]
    [InlineData("Email", "email")]
    [InlineData("MinLength(2)", "minLength")]
    [InlineData("MaxLength(9)", "maxLength")]
    public void A_string_rule_on_an_optional_is_read_with_its_presence(string attribute, string kind)
    {
        var compilation = Compile($"public sealed class Body {{ [{attribute}] public Optional<string> ContactMail {{ get; set; }} }}");
        var property = Property(compilation, "Body", "ContactMail");

        var rule = Assert.Single(ValidationRules.Read(property, true));

        Assert.Equal(kind, rule.Kind);
        Assert.Equal(ValidationPresence.OptionalInner, rule.Presence);
        Assert.Equal("ContactMail", rule.Member);
        Assert.Equal("contactMail", rule.Wire);
        Assert.True(ValidationGenerator.HasValidator(Type(compilation, "Body")));
    }

    [Theory(DisplayName = "a string rule on a plain string keeps the plain presence, and on a wrapper of another type makes no rule")]
    [InlineData("string", true)]
    [InlineData("string?", true)]
    [InlineData("Optional<int>", false)]
    [InlineData("Optional<string[]>", false)]
    [InlineData("Clearable<int>", false)]
    [InlineData("Optional<Optional<string>>", false)]
    public void A_string_rule_reads_only_a_string_or_a_wrapper_of_one(string type, bool rule)
    {
        var compilation = Compile($"public sealed class Body {{ [Email] public {type} V {{ get; set; }} }}");
        var property = Property(compilation, "Body", "V");

        var rules = ValidationRules.Read(property, true);

        Assert.Equal(rule, rules.Count == 1);
        Assert.All(rules, r => Assert.Equal(ValidationPresence.Plain, r.Presence));
        Assert.Empty(ValidationRules.Refused(property, true, ValidationKinds.All));
    }

    [Fact(DisplayName = "{Field} and {Name} of a rule on a wrapper are the member's wire name and its C# name")]
    public void The_field_of_a_wrapper_member_is_its_wire_name()
    {
        var compilation = Compile("""
            public sealed class Body
            {
                [Email(ErrorMessage = "{Field} / {Name}")] public Optional<string> ContactMail { get; set; }
            }
            """);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Probe.Body")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("ContactMail")!.SetValue(body, Optional<string>.Of("nobody"));

        Assert.Equal("contactMail / ContactMail", Overload(assembly, type)!.Invoke(null, [body]));
    }

    // ------------------------------------------------------------------------------------------------------------
    // The reader and the registry, with a synthetic strict kind: [Positive] takes an int.
    // ------------------------------------------------------------------------------------------------------------

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class PositiveAttribute : Attribute { }

        """;

    // The synthetic strict kind. It is written by the emitter's required checks, which need no check of its own: an int
    // subject is refused at its default, an int? subject when it is null or at its default. On a wrapper the guard has
    // shown the value is held, so the refusal is the zero of the inner value. `asked` records what Accepts and ArgsOf
    // are given.
    private static ValidationKind Positive(List<string>? asked = null, bool strict = true) => new(
        "Probe.PositiveAttribute", ValidationKinds.RequiredKind, "positive", "{Name} is not positive", strict,
        type =>
        {
            asked?.Add("accepts " + type.ToDisplayString());
            return type.SpecialType == SpecialType.System_Int32;
        },
        (type, _) =>
        {
            asked?.Add("args " + type.ToDisplayString());
            return [type.SpecialType == SpecialType.System_Int32 ? ValidationKinds.ShapeValue : ValidationKinds.ShapeNullableValue];
        })
    {
        AcceptedTypes = "int",
    };

    private static CSharpCompilation Compile(string declarations) => GeneratorCompileHarness.Compile(
        "ValidationOptionalClearable", Header + declarations, GeneratorCompileHarness.PlatformReferences());

    private static INamedTypeSymbol Type(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName("Probe." + name)!;

    private static IPropertySymbol Property(Compilation compilation, string type, string name) =>
        Type(compilation, type).GetMembers(name).OfType<IPropertySymbol>().Single();

    private const string Members = """
        public sealed class Body
        {
            [Positive] public int Plain { get; set; }
            [Positive] public int? Maybe { get; set; }
            [Positive] public Optional<int> Opt { get; set; }
            [Positive] public Optional<int?> OptMaybe { get; set; }
            [Positive] public Clearable<int> Clr { get; set; }
            [Positive] public Optional<string> OptText { get; set; }
            [Positive] public Optional<long> OptLong { get; set; }
            [Positive] public Clearable<System.Guid> ClrGuid { get; set; }
            [Positive] public Optional<Clearable<int>> Nested { get; set; }
            [Positive] public Optional<Optional<int>> Twice { get; set; }
            [Positive] public List<int> Items { get; set; } = [];
            [Positive] public Other.Optional<int> Alike { get; set; }
            [Positive] public Optional<int>[] Many { get; set; } = [];
        }

        public sealed class Box<T> where T : struct
        {
            [Positive] public Optional<T> Open { get; set; }
            [Positive] public Clearable<T> Held { get; set; }
            [Positive] public Optional<List<T>> Listed { get; set; }
        }

        public static class Other
        {
            public readonly record struct Optional<T>(bool IsPresent, T? Value);
        }
        """;

    // The rule each member gets from the strict kind: its presence, null when the kind does not take the member.
    public static TheoryData<string, string?> Reading() => new()
    {
        { "Plain", nameof(ValidationPresence.Plain) },
        { "Maybe", nameof(ValidationPresence.Plain) },
        { "Opt", nameof(ValidationPresence.OptionalInner) },
        { "OptMaybe", nameof(ValidationPresence.OptionalInner) },
        { "Clr", nameof(ValidationPresence.ClearableInner) },
        { "OptText", null },
        { "OptLong", null },
        { "ClrGuid", null },
        { "Nested", null },
        { "Twice", null },
        { "Items", null },
        { "Alike", null },
        { "Many", null },
    };

    [Theory(DisplayName = "a strict kind is asked about the inner type of an Optional<T> or a Clearable<T>, "
        + "once, and the presence is set by the reader")]
    [MemberData(nameof(Reading))]
    public void A_strict_kind_takes_the_inner_type(string member, string? presence)
    {
        var compilation = Compile(Members);
        var property = Property(compilation, "Body", member);
        var kind = Positive();

        var rules = ValidationRules.Read(property, true, [kind]);

        Assert.Equal(presence is null, rules.Count == 0);
        Assert.Equal(presence is not null, kind.Takes(property.Type));
        Assert.All(rules, r => Assert.Equal(presence, r.Presence.ToString()));
        Assert.Equal(presence is null, ValidationRules.Refused(property, true, [kind]).Any());
    }

    public static TheoryData<string, string> Asked() => new()
    {
        { "Opt", "args int" },
        { "OptMaybe", "args int?" },
        { "Clr", "args int" },
        { "Maybe", "args int?" },
        { "Plain", "args int" },
    };

    [Theory(DisplayName = "the arguments of a rule on a wrapper are read from the inner type, and of a plain member "
        + "from the member's own")]
    [MemberData(nameof(Asked))]
    public void The_arguments_are_read_from_the_inner_type(string member, string expected)
    {
        var compilation = Compile(Members);
        var asked = new List<string>();

        ValidationRules.Read(Property(compilation, "Body", member), true, [Positive(asked)]);

        Assert.Contains(expected, asked);
        Assert.Single(asked, a => a.StartsWith("args", Ordinal));
    }

    [Fact(DisplayName = "Accepts is evaluated on the inner type of a wrapper and on the wrapper only for a kind "
        + "that does not see through")]
    public void Accepts_is_asked_about_the_inner_type()
    {
        var compilation = Compile(Members);
        var asked = new List<string>();
        var kind = Positive(asked);

        Assert.True(kind.Takes(Property(compilation, "Body", "Opt").Type));
        Assert.Equal(["accepts Neemle.ApiLite.Optional<int>", "accepts int"], asked);
        asked.Clear();

        Assert.True(kind.Takes(Property(compilation, "Body", "Clr").Type));
        Assert.Equal(["accepts Neemle.ApiLite.Clearable<int>", "accepts int"], asked);
        asked.Clear();

        Assert.True(kind.Takes(Property(compilation, "Body", "OptMaybe").Type));
        Assert.Equal(
            ["accepts Neemle.ApiLite.Optional<int?>", "accepts int?", "accepts int"], asked);
        asked.Clear();

        var sealedKind = kind with { SeesInner = false };
        Assert.False(sealedKind.Takes(Property(compilation, "Body", "Opt").Type));
        Assert.Equal(["accepts Neemle.ApiLite.Optional<int>"], asked);
    }

    [Fact(DisplayName = "a kind that is not strict sees through a wrapper too, but not through a Nullable")]
    public void A_lenient_kind_sees_through_a_wrapper_and_not_a_nullable()
    {
        var compilation = Compile(Members);
        var lenient = Positive(strict: false);

        Assert.True(lenient.Takes(Property(compilation, "Body", "Plain").Type));
        Assert.False(lenient.Takes(Property(compilation, "Body", "Maybe").Type));
        Assert.True(lenient.Takes(Property(compilation, "Body", "Opt").Type));
        Assert.True(lenient.Takes(Property(compilation, "Body", "Clr").Type));
        Assert.False(lenient.Takes(Property(compilation, "Body", "OptMaybe").Type));
        Assert.Empty(ValidationRules.Refused(Property(compilation, "Body", "OptText"), true, [lenient]));
    }

    [Fact(DisplayName = "[Required] does not see through a wrapper, and no other kind of the registry is told not to")]
    public void Only_required_does_not_see_through()
    {
        Assert.False(ValidationKinds.Required.SeesInner);
        Assert.All(ValidationKinds.All.Where(k => k != ValidationKinds.Required), k => Assert.True(k.SeesInner));
        var compilation = Compile("public sealed class Body { public Optional<int> V { get; set; } }");

        Assert.False(ValidationKinds.Required.Takes(Property(compilation, "Body", "V").Type));
    }

    [Fact(DisplayName = "the refusal of a strict kind names the wrapper type the member has")]
    public void The_refusal_names_the_wrapper()
    {
        var compilation = Compile(Members);

        var refusals = ValidationFindings.Refusals(Type(compilation, "Body"), compilation.Assembly, [Positive()]);

        Assert.Equal(
            ["OptText", "OptLong", "ClrGuid", "Nested", "Twice", "Items", "Alike", "Many"],
            refusals.Select(r => r.Property));
        Assert.Equal(
            ["Optional<string>", "Optional<long>", "Clearable<Guid>", "Optional<Clearable<int>>",
                "Optional<Optional<int>>", "List<int>", "Optional<int>", "Optional<int>[]"],
            refusals.Select(r => r.Type));
    }

    [Fact(DisplayName = "a wrapper that holds a type parameter is not judged at the generic declaration")]
    public void A_wrapper_of_a_type_parameter_is_not_judged()
    {
        var compilation = Compile(Members);

        Assert.Empty(ValidationFindings.Refusals(Type(compilation, "Box`1"), compilation.Assembly, [Positive()]));
    }

    // ------------------------------------------------------------------------------------------------------------
    // What the synthetic kind writes: the validator runs the check on the inner value only when the wrapper holds one.
    // ------------------------------------------------------------------------------------------------------------

    private static readonly Lazy<(Assembly Assembly, string Text, Diagnostic[] Warnings)> Synthetic = new(() =>
    {
        var compilation = Compile("""
            public sealed class Maybe { [Positive] public int? V { get; set; } }
            public sealed class Opt { [Positive] public Optional<int> V { get; set; } }
            public sealed class OptMaybe { [Positive] public Optional<int?> V { get; set; } }
            public sealed class Clr { [Positive] public Clearable<int> V { get; set; } }
            """);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator([Positive()]));
        Assert.Empty(run.Diagnostics);
        var warnings = run.Output.GetDiagnostics()
            .Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error).ToArray();
        return (GeneratorCompileHarness.EmitAndLoad(run), run.Text("ApiLite.Validators.g.cs"), warnings);
    });

    private static string? Validate(string type, object? value)
    {
        var assembly = Synthetic.Value.Assembly;
        var clr = assembly.GetType("Probe." + type)!;
        var body = Activator.CreateInstance(clr)!;
        clr.GetProperty("V")!.SetValue(body, value);
        return (string?)Overload(assembly, clr)!.Invoke(null, [body]);
    }

    private const string Refused = "V is not positive";

    [Fact(DisplayName = "a plain member is checked in every state, a null included: the rule of a Check is called on null")]
    public void A_plain_member_is_checked_on_null()
    {
        Assert.Equal(Refused, Validate("Maybe", null));
        Assert.Equal(Refused, Validate("Maybe", 0));
        Assert.Null(Validate("Maybe", 5));
    }

    [Theory(DisplayName = "an Optional<T> is checked only when it is present and its value is not null")]
    [InlineData("Opt", "absent", false)]
    [InlineData("Opt", "invalid", true)]
    [InlineData("Opt", "valid", false)]
    [InlineData("OptMaybe", "absent", false)]
    [InlineData("OptMaybe", "null", false)]
    [InlineData("OptMaybe", "invalid", true)]
    [InlineData("OptMaybe", "valid", false)]
    public void An_optional_is_checked_only_when_present(string type, string state, bool refused)
    {
        object value = (type, state) switch
        {
            ("Opt", "absent") => Optional<int>.Absent,
            ("Opt", "invalid") => Optional<int>.Of(0),
            ("Opt", _) => Optional<int>.Of(5),
            (_, "absent") => Optional<int?>.Absent,
            (_, "null") => Optional<int?>.Of(null),
            (_, "invalid") => Optional<int?>.Of(0),
            _ => Optional<int?>.Of(5),
        };

        Assert.Equal(refused ? Refused : null, Validate(type, value));
    }

    [Theory(DisplayName = "a Clearable<T> is checked only when it is Set")]
    [InlineData("unchanged", false)]
    [InlineData("cleared", false)]
    [InlineData("set-invalid", true)]
    [InlineData("set-valid", false)]
    public void A_clearable_is_checked_only_when_set(string state, bool refused)
    {
        object value = state switch
        {
            "unchanged" => Clearable<int>.Unchanged,
            "cleared" => Clearable<int>.Cleared,
            "set-invalid" => Clearable<int>.Of(0),
            _ => Clearable<int>.Of(5),
        };

        Assert.Equal(refused ? Refused : null, Validate("Clr", value));
    }

    [Fact(DisplayName = "the presence guard is written by one helper: one guard for each rule of a wrapper, none for a plain one")]
    public void The_guard_is_written_once_for_each_rule()
    {
        var text = GeneratorCompileHarness.Flat(Synthetic.Value.Text);

        Assert.Contains(
            "Validate(global::Probe.Maybe d) { if (d.V is null || d.V.Value == default) "
            + "{ return \"V is not positive\"; } return null; }",
            text, Ordinal);
        Assert.Contains(
            "Validate(global::Probe.Opt d) { if (d.V.IsPresent && d.V.Value is { }) "
            + "{ if (d.V.Value == default) { return \"V is not positive\"; } } return null; }",
            text, Ordinal);
        Assert.Contains(
            "Validate(global::Probe.OptMaybe d) { if (d.V.IsPresent && d.V.Value is { }) "
            + "{ if (d.V.Value is null || d.V.Value.Value == default) { return \"V is not positive\"; } } return null; }",
            text, Ordinal);
        Assert.Contains(
            "Validate(global::Probe.Clr d) { if (d.V.IsSet) "
            + "{ if (d.V.Value.GetValueOrDefault() == default) { return \"V is not positive\"; } } return null; }",
            text, Ordinal);
        Assert.Equal(2, Regex.Matches(text, @"d\.V\.IsPresent").Count);
        Assert.Single(Regex.Matches(text, @"d\.V\.IsSet"));
    }

    [Fact(DisplayName = "the validator of a wrapper compiles without a warning, whatever the inner type holds")]
    public void The_guarded_validator_compiles_clean()
    {
        Assert.Empty(Synthetic.Value.Warnings);
    }

    [Fact(DisplayName = "the helper is the only place that writes a presence test: the generator holds one of each literal")]
    public void The_helper_is_the_only_presence_emitter()
    {
        var directory = Path.GetDirectoryName(
            LibraryTree.Path("src", "Neemle.ApiLite.Generator", "Neemle.ApiLite.Generator.csproj"))!;
        var files = Directory.GetFiles(directory, "*.cs");

        foreach (var literal in new[] { "\"IsPresent\"", "\"IsSet\"" })
        {
            var holders = files.Where(f => File.ReadAllText(f).Contains(literal, Ordinal)).Select(Path.GetFileName);
            Assert.Equal(["ValidationEmit.cs"], holders);
            Assert.Equal(1, File.ReadAllText(Path.Combine(directory, "ValidationEmit.cs")).Split(literal).Length - 1);
        }
    }

    [Fact(DisplayName = "a legacy rule carries the plain presence, and two rules differing only in presence are two rules")]
    public void The_presence_is_part_of_the_rule()
    {
        var plain = new ValidationRule("email", "V", "v", [], "{Name}", "email");

        Assert.Equal(ValidationPresence.Plain, plain.Presence);
        Assert.NotEqual(plain, plain with { Presence = ValidationPresence.OptionalInner });
        Assert.NotEqual(
            plain with { Presence = ValidationPresence.ClearableInner },
            plain with { Presence = ValidationPresence.OptionalInner });
    }
}
