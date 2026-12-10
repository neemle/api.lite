using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-95 (APIL-72 L08), the F3 obligation of the APIL-92 review: everything the validation generator asks of the
// registry (the reader, the skipped-rule report of APILITE032, HasValidator, HasRules and RuledProperties) reads the
// registry the generator was given, not ValidationKinds.All. The kind is a strict one injected next to the shipped
// six, as a later leaf would add one; the same members under the shipped registry have no rule at all, which is what
// shows the injected registry is the one read.
[Trait("Layer", "Unit")]
public sealed class ValidationInjectedRegistryTests
{
    private const string SourcePath = "/proj/Probe.cs";

    private const string Source = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class NumberAttribute : Attribute { }

        public sealed class Unreadable
        {
            [Number] public static int Static { get; set; }
            [Number] public int this[int index] { get => 0; set { } }
            [Number] public int NoGetter { set { } }
            [Number] public int PrivateGetter { private get; set; }
        }

        public sealed class Readable
        {
            [Number] public int Count { get; set; }
            [Number] public int Other { get; set; }
        }
        """;

    private static ValidationKind Number() => new(
        "Probe.NumberAttribute", "number", "number", "{Name} must be a number", true,
        type => type.SpecialType == SpecialType.System_Int32, (_, _) => [])
    {
        AcceptedTypes = "int",
    };

    private static IReadOnlyList<ValidationKind> Injected() => [.. ValidationKinds.All, Number()];

    private static GeneratorCompileHarness.Outcome Run(IIncrementalGenerator generator) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "ValidationInjected_" + Guid.NewGuid().ToString("N"),
                [GeneratorCompileHarness.Parse(Source, path: SourcePath)],
                GeneratorCompileHarness.PlatformReferences()),
            generator);

    private static INamedTypeSymbol Type(GeneratorCompileHarness.Outcome run, string name) =>
        run.Output.GetTypeByMetadataName("Probe." + name)!;

    public static TheoryData<string> Unreadables() => new()
    {
        { "it is static" },
        { "it is an indexer" },
        { "it has no getter" },
        { "its getter is not public or internal" },
    };

    [Theory(DisplayName = "an injected strict kind on a member the validator cannot read is reported as skipped (APILITE032)")]
    [MemberData(nameof(Unreadables))]
    public void An_injected_kind_on_an_unreadable_member_is_reported(string why)
    {
        var run = Run(new ValidationGenerator(Injected()));

        Assert.Contains(run.Diagnostics, d => d.Id == "APILITE032" && d.GetMessage().Contains(why, Ordinal));
    }

    [Fact(DisplayName = "the four unreadable shapes are four reports, and the other kinds of the registry are not involved")]
    public void The_four_shapes_are_four_reports()
    {
        var run = Run(new ValidationGenerator(Injected()));

        Assert.Equal(["APILITE032", "APILITE032", "APILITE032", "APILITE032"], run.Diagnostics.Select(d => d.Id).ToArray());
        Assert.All(run.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        // The type with only unreadable members has no overload; the readable one has.
        var generated = run.Text("ApiLite.Validators.g.cs");
        Assert.DoesNotContain("Probe.Unreadable d", generated, Ordinal);
        Assert.Contains("Probe.Readable d", generated, Ordinal);
    }

    [Fact(DisplayName = "the same members under the shipped registry have no rule: nothing is reported")]
    public void The_shipped_registry_does_not_know_the_kind()
    {
        var run = Run(new ValidationGenerator());

        Assert.Empty(run.Diagnostics);
        Assert.False(ValidationGenerator.HasRules(Type(run, "Unreadable")));
        Assert.False(ValidationGenerator.HasRules(Type(run, "Readable")));
        Assert.Empty(ValidationGenerator.RuledProperties(Type(run, "Readable")));
    }

    [Fact(DisplayName = "HasRules counts a skipped rule of the injected registry, HasValidator does not (no overload is written)")]
    public void HasRules_and_HasValidator_read_the_injected_registry()
    {
        var run = Run(new ValidationGenerator(Injected()));
        var unreadable = Type(run, "Unreadable");
        var assembly = run.Output.Assembly;

        Assert.True(ValidationGenerator.HasRules(unreadable, Injected()));
        Assert.False(ValidationGenerator.HasValidator(unreadable, assembly, Injected()));
        Assert.False(ValidationGenerator.HasRules(unreadable, ValidationKinds.All));
        Assert.False(ValidationGenerator.HasValidator(unreadable, assembly, ValidationKinds.All));
        Assert.False(ValidationGenerator.HasValidator(unreadable, assembly));
    }

    [Fact(DisplayName = "HasValidator and RuledProperties of a readable member read the injected registry")]
    public void A_readable_member_of_the_injected_registry_has_a_validator()
    {
        var run = Run(new ValidationGenerator(Injected()));
        var readable = Type(run, "Readable");
        var assembly = run.Output.Assembly;

        Assert.True(ValidationGenerator.HasValidator(readable, assembly, Injected()));
        Assert.True(ValidationGenerator.HasRules(readable, Injected()));
        Assert.Equal(["Count", "Other"], ValidationGenerator.RuledProperties(readable, Injected()).Order().ToArray());
        Assert.False(ValidationGenerator.HasValidator(readable, assembly, ValidationKinds.All));
        Assert.False(ValidationGenerator.HasValidator(readable));
        Assert.Empty(ValidationGenerator.RuledProperties(readable, ValidationKinds.All));
    }

    [Fact(DisplayName = "the one-argument predicates read the shipped registry, as the endpoint and tool generators call them")]
    public void The_one_argument_forms_read_the_shipped_registry()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationInjectedShipped",
            """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed class Body { [Minimum(1)] public int A { get; set; } [Maximum(1)] public static int Static { get; set; } }
            """,
            GeneratorCompileHarness.PlatformReferences());
        var body = compilation.GetTypeByMetadataName("Probe.Body")!;

        Assert.True(ValidationGenerator.HasRules(body));
        Assert.True(ValidationGenerator.HasValidator(body));
        Assert.True(ValidationGenerator.HasValidator(body, compilation.Assembly));
        Assert.Equal(["A"], ValidationGenerator.RuledProperties(body).ToArray());
        Assert.True(ValidationGenerator.HasRules(body, ValidationKinds.All));
    }

    [Fact(DisplayName = "[Minimum] on a static property and an indexer is APILITE032 through the shipped registry")]
    public void A_shipped_strict_kind_on_an_unreadable_member_is_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationInjectedBound",
            """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed class Body
            {
                [Minimum(1)] public static int Static { get; set; }
                [Maximum(1)] public int this[int i] { get => 0; set { } }
            }
            """,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Equal(["APILITE032", "APILITE032"], run.Diagnostics.Select(d => d.Id).ToArray());
    }
}
