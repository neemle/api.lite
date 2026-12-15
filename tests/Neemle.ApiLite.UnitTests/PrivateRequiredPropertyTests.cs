using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-39: a property of the type itself that carries a validation rule but that the generated validator cannot read as
// d.Name (private, protected, a private getter, static, set-only, an indexer) used to make ApiLite.Validators.g.cs fail
// to compile (CS0122, CS0176, CS0154, and for an indexer GEN003). The rule is now left out and reported with APILITE032
// at the property; a readable sibling is still validated.
[Trait("Layer", "Unit")]
public sealed class PrivateRequiredPropertyTests
{
    private const string Required = "[Neemle.ApiLite.Validation.Required]";

    public static TheoryData<string, string> Unreadable => new()
    {
        { "Hidden", Required + " private string Hidden { get; set; } = \"\";" },
        { "Guarded", Required + " protected string Guarded { get; set; } = \"\";" },
        { "PrivateGet", Required + " public string PrivateGet { private get; set; } = \"\";" },
        { "Shared", Required + " public static string Shared { get; set; } = \"\";" },
        { "SetOnly", Required + " public string SetOnly { set { } }" },
        { "this", Required + " public string this[int index] { get => \"\"; set { } }" },
    };

    private static string Source(string property) => $$"""
        namespace Wire;

        public class Body
        {
            {{property}}

            [Neemle.ApiLite.Validation.Required]
            public string Other { get; set; } = "";
        }

        public class Lonely
        {
            {{property}}
        }
        """;

    private static (Compilation Output, Diagnostic[] Diagnostics, string Validators) Generate(string property)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PrivateRequired", Source(property), GeneratorCompileHarness.ShippedReferences());
        var (output, diagnostics, _) = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        var validators = string.Concat(output.SyntaxTrees.Select(t => t.ToString())
            .Where(t => t.Contains("class GeneratedValidation", StringComparison.Ordinal)));
        return (output, [.. diagnostics], validators);
    }

    [Theory(DisplayName = "an unreadable property with a rule makes no rule: the generated validator compiles and the "
                          + "readable sibling is validated")]
    [MemberData(nameof(Unreadable))]
    public void The_validator_compiles_and_the_sibling_is_validated(string name, string property)
    {
        var (output, diagnostics, validators) = Generate(property);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(
            errors.Count == 0, $"{name}: " + string.Join(" | ", errors.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Contains("Other is required", validators, StringComparison.Ordinal);
        Assert.DoesNotContain(name == "this" ? "d[" : "d." + name, validators, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the rule that is left out is reported with APILITE032 at the property, once for each type "
                          + "that declares it")]
    [MemberData(nameof(Unreadable))]
    public void The_skipped_rule_is_reported_at_the_property(string name, string property)
    {
        var (_, diagnostics, _) = Generate(property);

        var reported = diagnostics.Where(d => d.Id == "APILITE032").ToList();
        Assert.Equal(2, reported.Count);
        Assert.All(reported, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        var named = name == "this" ? "the indexer" : $"property '{name}'";
        Assert.All(reported, d => Assert.Contains(named, d.GetMessage(), StringComparison.OrdinalIgnoreCase));
        // The first declaration is the member of Body, below the namespace line, a blank line, the class line and its
        // brace; the line and column are those of the name in the text of the property.
        var lines = Source(property).Split('\n');
        var line = Array.FindIndex(lines, l => l.Contains(property, StringComparison.Ordinal));
        var column = lines[line].IndexOf(name, StringComparison.Ordinal);
        Assert.Contains(reported, d => d.Location.GetLineSpan().StartLinePosition == new LinePosition(line, column));
    }

    [Theory(DisplayName = "the advice of APILITE032 fits the reason: a getter is no help to a static property or an "
                          + "indexer")]
    [InlineData("Hidden", "public or internal getter")]
    [InlineData("SetOnly", "public or internal getter")]
    [InlineData("Shared", "Make it an instance property")]
    [InlineData("this", "Put the rule on a property the validator can read")]
    public void The_advice_fits_the_reason(string name, string advice)
    {
        var property = Unreadable.Select(r => ((string)r[0], (string)r[1])).Single(r => r.Item1 == name).Item2;

        var (_, diagnostics, _) = Generate(property);

        var message = diagnostics.First(d => d.Id == "APILITE032").GetMessage();
        Assert.Contains(advice, message, StringComparison.Ordinal);
        Assert.DoesNotContain("Give the property such a getter", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a type whose only rule is on an unreadable property gets no validator")]
    [MemberData(nameof(Unreadable))]
    public void A_type_with_only_the_unreadable_property_has_no_validator(string name, string property)
    {
        var (output, _, validators) = Generate(property);

        var lonely = output.GetTypeByMetadataName("Wire.Lonely")!;
        Assert.False(ValidationGenerator.HasValidator(lonely), name);
        Assert.DoesNotContain("Wire.Lonely", validators, StringComparison.Ordinal);
        Assert.Contains("Wire.Body", validators, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a generic body whose only rule is on an unreadable property keeps APILITE030 and also gets "
                        + "APILITE032")]
    public void A_generic_body_with_only_an_unreadable_rule_is_reported_twice()
    {
        const string source = """
            using Neemle.ApiLite;
            namespace Wire;
            public sealed class Payload<T>
            {
                [Neemle.ApiLite.Validation.Required] private string Name { get; set; } = "";
            }
            [ApiController("probe")]
            public sealed class ProbeController
            {
                [Post("x")]
                public System.Threading.Tasks.Task<Outcome<int>> Post(Payload<System.Guid> body) =>
                    throw new System.NotImplementedException();
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "PrivateRequiredGeneric", source, GeneratorCompileHarness.ShippedReferences());

        var (output, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.Contains(diagnostics, d => d.Id == "APILITE030");
        Assert.Contains(diagnostics, d => d.Id == "APILITE032");
        Assert.True(ValidationGenerator.HasRules(output.GetTypeByMetadataName("Wire.Payload`1")!));
    }

    [Fact(DisplayName = "an override that declares only a setter keeps the base rule, checked through the getter it "
                        + "inherits")]
    public void An_override_with_only_a_setter_is_checked_by_the_inherited_rule()
    {
        const string source = """
            namespace Wire;
            public class Base
            {
                [Neemle.ApiLite.Validation.Required] public virtual string Name { get; set; } = "";
            }
            public class Derived : Base { public override string Name { set { } } }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "PrivateRequiredOverride", source, GeneratorCompileHarness.ShippedReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Empty(run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var derived = assembly.GetType("Wire.Derived")!;
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [derived])!;
        Assert.Equal("Name is required", validate.Invoke(null, [Activator.CreateInstance(derived)]));
    }

    [Fact(DisplayName = "an edit elsewhere in the file of a type with a skipped rule is a cache hit of the read step")]
    public void An_edit_after_the_type_is_a_cache_hit()
    {
        var source = Source(Required + " private string Hidden { get; set; } = \"\";");
        var before = GeneratorCompileHarness.Parse(source, path: "Rows.cs");
        var compilation = GeneratorCompileHarness.Compile(
            "PrivateRequiredCache", [before], GeneratorCompileHarness.ShippedReferences());
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ValidationGenerator().AsSourceGenerator()],
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));
        driver = driver.RunGenerators(compilation);

        var edited = GeneratorCompileHarness.Parse(source + "\n// a comment after the types\n", path: "Rows.cs");
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(before, edited));

        var reasons = driver.GetRunResult().Results.Single().TrackedSteps[ValidationGenerator.ReadStep]
            .SelectMany(s => s.Outputs).Select(o => o.Reason).ToList();
        Assert.NotEmpty(reasons);
        Assert.All(reasons, r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"read step: {r}"));
    }
}
