using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): ValidationGenerator over sources, read as the validator text and the diagnostics
// it writes: which rule each kind of property gets, what an override inherits, and what a type with no rule writes
// (nothing). The kind and place of a rule the generator never writes are asked of ValidationEmit and SkippedRule.
[Trait("Layer", "Unit")]
public sealed class ValidationCoverageTests
{
    private const string Source = """
        using System;
        using Neemle.ApiLite.Validation;
        namespace V
        {
            public class Quiet : Exception { }
            public enum Kind { A, B }
            public class Bag
            {
                [Required] public Guid? G { get; set; }
                [Required] public DateTime? D { get; set; }
                [Required] public DateTimeOffset? O { get; set; }
                [Required] public int? N { get; set; }
                [Required] public double? F { get; set; }
                [Required] public bool? B { get; set; }
                [Required] public Kind? E { get; set; }
                [Required] public DateOnly? Day { get; set; }
                [Required] public DateTimeOffset Stamp { get; set; }
                [Required] public Kind Plain { get; set; }
                [Required] public string Name { get; set; } = "";
                [Required] public object Loose { get; set; } = "";
                [Email] public int NotText { get; set; }
                [MinLength(2)] public int Short { get; set; }
                [MaxLength(3)] public int Long { get; set; }
            }
            public class Parent { [Required] public virtual string? Name { get; set; } }
            public class Child : Parent { public override string? Name { get; set; } }
            public class Hidden : Parent { [MinLength(4)] public new string? Name { get; set; } }
            public class Lost { [Required] public string Writer { set { } } }
        }
        """;

    private static GeneratorCompileHarness.Outcome Run(string source = Source) => GeneratorCompileHarness.Run(
        GeneratorCompileHarness.Compile("ValidationCoverage", source, GeneratorCompileHarness.ShippedReferences()),
        new ValidationGenerator());

    [Fact(DisplayName = "a nullable value whose default is absent is refused when it is null or its default; one "
                        + "whose default can be meant, only when it is null; a type with no rule writes nothing")]
    public void Each_kind_of_property_gets_its_rule()
    {
        var text = GeneratorCompileHarness.Flat(Run().Text("ApiLite.Validators.g.cs"));

        foreach (var name in new[] { "G", "D", "O", "N", "F" })
            Assert.Contains(
                $"if (d.{name} is null || d.{name}.Value == default) {{ return \"{name} is required\"; }}", text);
        foreach (var name in new[] { "B", "E", "Day" })
            Assert.Contains($"if (d.{name} is null) {{ return \"{name} is required\"; }}", text);
        Assert.Contains("if (d.Stamp == default) { return \"Stamp is required\"; }", text);
        Assert.DoesNotContain("Plain", text);
        Assert.Contains("Name is required", text);
        Assert.DoesNotContain("Loose", text);
        Assert.DoesNotContain("NotText", text);
        Assert.DoesNotContain("Quiet", text);
    }

    [Fact(DisplayName = "a length rule is written for a string only, and an override carries the rules of the "
                        + "property it overrides")]
    public void Lengths_and_overrides()
    {
        var text = GeneratorCompileHarness.Flat(Run().Text("ApiLite.Validators.g.cs"));

        Assert.DoesNotContain("Short", text);
        Assert.DoesNotContain("Long", text);
        Assert.Contains("Validate(global::V.Child d)", text);
        Assert.Contains("Validate(global::V.Parent d)", text);
        Assert.Contains("Validate(global::V.Hidden d) { if ((d.Name?.Length ?? 0) < 4)", text);
    }

    [Fact(DisplayName = "a rule on a property that cannot be read is reported where it is declared")]
    public void A_lost_rule_is_reported()
    {
        var report = Assert.Single(Run().Diagnostics, d => d.Id == "APILITE032");

        Assert.Contains("'V.Lost'", report.GetMessage());
        Assert.Contains("it has no getter", report.GetMessage());
        Assert.NotEqual(Location.None, report.Location);
    }

    [Fact(DisplayName = "a skipped rule of a property with no source location is reported nowhere in particular")]
    public void A_property_without_a_location_is_reported_nowhere()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Library", Source, GeneratorCompileHarness.ShippedReferences());
        using var stream = new MemoryStream();
        Assert.True(compilation.Emit(stream).Success);
        var consumer = GeneratorCompileHarness.Compile(
            "Consumer", "public class C { }",
            [.. GeneratorCompileHarness.ShippedReferences(), MetadataReference.CreateFromImage(stream.ToArray())]);
        var property = consumer.GetTypeByMetadataName("V.Lost")!.GetMembers("Writer")
            .OfType<IPropertySymbol>().Single();

        var skipped = ValidationGenerator.Skipped(property, consumer.GetTypeByMetadataName("V.Lost")!);

        Assert.Equal((0, ""), (skipped.Length, skipped.Path));
        Assert.Equal(Location.None, skipped.Where());
        Assert.Equal("it has no getter", skipped.Why);
    }

    [Fact(DisplayName = "a rule of a kind the model never makes writes no check, and the others write theirs")]
    public void An_unknown_kind_writes_no_check()
    {
        var text = ValidationEmit.Render([("V.T", [("P", "unheard-of", 3), ("Q", "min", 2)])]);

        Assert.DoesNotContain("P ", text.Replace("global::V.T d", ""));
        Assert.Contains("Q must be at least 2 characters", text);
        Assert.Contains("Validate(global::V.T d)", text);
    }
}
