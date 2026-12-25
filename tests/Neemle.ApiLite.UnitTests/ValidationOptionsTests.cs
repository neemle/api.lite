using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-117: ApiLitePublishValidation and ApiLiteValidationErrors, read in one place and reported once each.
[Trait("Layer", "Unit")]
public sealed class ValidationOptionsTests
{
    private const string Publish = "build_property.ApiLitePublishValidation";

    private const string Errors = "build_property.ApiLiteValidationErrors";

    private const string Validated = """
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class One { [Required] public string? A { get; set; } }
        public sealed class Two { [MaxLength(3)] public string? B { get; set; } }
        public sealed class Three { [Minimum(1)] public int C { get; set; } }
        """;

    private static BuildProperties Properties(string? publish, string? errors, bool standDown = false)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (publish is not null) values[Publish] = publish;
        if (errors is not null) values[Errors] = errors;
        if (standDown) values["build_property.ApiLitePreCompile"] = "true";
        return new BuildProperties(values);
    }

    private static ValidationOptions Read(string? publish, string? errors) =>
        ValidationOptions.From(ApiLiteBindings.From(Properties(publish, errors).GlobalOptions));

    private static GeneratorCompileHarness.Outcome Run(BuildProperties properties, string source = Validated) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Options", source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false),
            properties, new ValidationGenerator());

    private static string[] Reports(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Where(d => d.Id == "APILITE046")
            .Select(d => d.Severity + ": " + d.GetMessage())];

    private static string Generated(GeneratorCompileHarness.Outcome run) =>
        string.Concat(run.Output.SyntaxTrees.Skip(1).Select(tree => tree.ToString()));

    [Theory(DisplayName = "[UC-025] an absent or blank property is its default, and each accepted value is read in any "
                          + "case with spaces around it")]
    [InlineData(null, null, false, false)]
    [InlineData("", "  ", false, false)]
    [InlineData("true", "list", true, true)]
    [InlineData(" TRUE ", " List ", true, true)]
    [InlineData("False", "FIRST", false, false)]
    public void Accepted_values(string? publish, string? errors, bool publishExisting, bool listErrors)
    {
        var options = Read(publish, errors);

        Assert.Equal((publishExisting, listErrors), (options.PublishExisting, options.ListErrors));
        Assert.Empty(options.Refused);
        Assert.Empty(Reports(Run(Properties(publish, errors))));
    }

    [Fact(DisplayName = "[UC-025] a value that is not accepted is one error for the compilation, and the default is used")]
    public void One_refused_value()
    {
        Assert.Equal(
            ["Error: ApiLitePublishValidation is 'yes'; it must be 'false' or 'true'. 'false' is used."],
            Reports(Run(Properties("yes", "list"))));
        Assert.Equal((false, true), (Read("yes", "list").PublishExisting, Read("yes", "list").ListErrors));
        Assert.Equal((true, false), (Read("true", "all").PublishExisting, Read("true", "all").ListErrors));
    }

    [Fact(DisplayName = "[UC-025] two refused values are two errors, also where nothing is validated")]
    public void Two_refused_values()
    {
        string[] expected =
        [
            "Error: ApiLitePublishValidation is '1'; it must be 'false' or 'true'. 'false' is used.",
            "Error: ApiLiteValidationErrors is 'all'; it must be 'first' or 'list'. 'first' is used.",
        ];

        Assert.Equal(expected, Reports(Run(Properties("1", "all"))));
        Assert.Equal(expected, Reports(Run(Properties("1", "all"), "namespace Probe; public sealed class Plain;")));
    }

    [Fact(DisplayName = "[UC-025] the generators that stand down report nothing")]
    public void Stand_down()
    {
        var run = Run(Properties("yes", "all", standDown: true));

        Assert.Empty(run.Diagnostics);
        Assert.Equal("", Generated(run));
    }

    [Theory(DisplayName = "[UC-025] publishing and a refused value change no emitted byte")]
    [InlineData("true", null)]
    [InlineData("yes", "all")]
    public void The_generated_text_does_not_depend_on_the_values(string? publish, string? errors)
    {
        var baseline = Generated(Run(Properties(null, null)));

        Assert.Contains("GeneratedValidation", baseline, Ordinal);
        Assert.Equal(baseline, Generated(Run(Properties(publish, errors))));
    }

    [Theory(DisplayName = "[UC-025] list adds the Collect methods and changes no Validate method")]
    [InlineData(null, "list")]
    [InlineData("true", "list")]
    public void List_adds_Collect_and_keeps_Validate(string? publish, string? errors)
    {
        var baseline = Run(Properties(null, null));
        var listed = Run(Properties(publish, errors));

        Assert.NotEmpty(Methods(baseline, "Validate"));
        Assert.Equal(Methods(baseline, "Validate"), Methods(listed, "Validate"));
        Assert.Empty(Methods(baseline, "Collect"));
        Assert.NotEmpty(Methods(listed, "Collect"));
    }

    private static string[] Methods(GeneratorCompileHarness.Outcome run, string prefix) =>
        [.. run.Output.SyntaxTrees.Skip(1)
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method.Identifier.Text.StartsWith(prefix, Ordinal))
            .Select(method => method.ToString())];

    [Fact(DisplayName = "[UC-025] equal properties give equal options, so the pipeline sees no change")]
    public void The_value_is_equal_for_equal_input()
    {
        Assert.Equal(Read("yes", "all"), Read("yes", "all"));
        Assert.Equal(Read("yes", "all").GetHashCode(), Read("yes", "all").GetHashCode());
        Assert.NotEqual(Read("yes", "all"), Read("no", "all"));
        Assert.NotEqual(Read("true", null), Read(null, null));
    }
}
