using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckPublishTests
{
    private const string Source = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxCheck;

        public sealed class Body
        {
            {ATTRIBUTE}
            [Required] public string? Name { get; set; }
            public static bool Ok(string? v) => true;
        }

        [ApiController("probe")]
        public class ProbeController
        {
            [Post("")]
            public Task<IResult> Save(Body body) => Task.FromResult(Results.Ok());
        }
        """;

    private static string OpenApi(string attribute)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "FxCheck", Source.Replace("{ATTRIBUTE}", attribute, StringComparison.Ordinal),
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return run.Text("ApiLite.OpenApi.g.cs");
    }

    [Fact(DisplayName = "[UC-026] a Check on a body member leaves the published OpenAPI document byte-identical")]
    public void A_check_leaves_the_openapi_document_unchanged()
    {
        var without = OpenApi("");
        var with = OpenApi("[Check(nameof(Ok))] [Check(typeof(Body), nameof(Ok), ErrorMessage = \"{Name}\")]");

        Assert.Contains("probe", without, StringComparison.Ordinal);
        Assert.Contains("required", without, StringComparison.Ordinal);
        Assert.Equal(without, with);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a Check on an action parameter, where nothing reads it, is reported")]
    public void A_check_on_an_action_parameter_is_reported()
    {
        var source = Source.Replace("{ATTRIBUTE}", "", StringComparison.Ordinal)
            .Replace("Save(Body body)", "Save([Check(\"Ok\")] string q, Body body)", StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "FxCheckParam", source, GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        Assert.Contains(run.Diagnostics, d => d.Id == "APILITE006");
    }

    [Fact(DisplayName = "[UC-025] the attribute is constructed and read in the unit stage")]
    public void The_attribute_is_constructed_directly()
    {
        var named = new CheckAttribute("Ok") { ErrorMessage = "text", Code = "code" };
        var held = new CheckAttribute(typeof(ValidationCheckPublishTests), "Ok");

        Assert.Equal(("text", "code", null, null), (named.ErrorMessage, named.Code, held.ErrorMessage, held.Code));
    }

    private static readonly string[] OneTypeFiles =
    [
        "src/Neemle.ApiLite.Runtime/CheckAttribute.cs", "src/Neemle.ApiLite.Generator/CheckMethods.cs",
        "src/Neemle.ApiLite.Generator/CheckParameter.cs", "src/Neemle.ApiLite.Generator/CheckRefusal.cs",
        "src/Neemle.ApiLite.Generator/MethodResolution.cs", "src/Neemle.ApiLite.Generator/ValidationSite.cs",
    ];

    private static string Read(string path) => File.ReadAllText(LibraryTree.Path(path.Split('/')));

    [Fact(DisplayName = "[UC-025] the files of the Check resolution keep 120 columns and one type per file")]
    public void The_files_keep_the_maintainability_limits()
    {
        string[] wide =
        [
            .. OneTypeFiles, "src/Neemle.ApiLite.Generator/ValidationGenerator.cs",
            "src/Neemle.ApiLite.Generator/ValidationRules.cs",
        ];

        Assert.All(OneTypeFiles, path => Assert.Equal(
            1, Read(path).Split('\n').Count(line => line.StartsWith("internal ", Ordinal)
                || line.StartsWith("public ", Ordinal))));
        Assert.All(wide, path => Assert.All(
            Read(path).Split('\n'), line => Assert.True(line.Length <= 120, path + ": " + line)));
    }

    [Fact(DisplayName = "[UC-025] what is written for a reader states that the validator calls the method and "
                        + "does not catch its exception")]
    public void The_texts_state_what_exists()
    {
        var doc = Read("docs/diagnostics.md");
        var section = doc[doc.IndexOf("## APILITE044", Ordinal)..];
        var notes = Read("src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md");
        var attribute = Read("src/Neemle.ApiLite.Runtime/CheckAttribute.cs");

        Assert.All(
            new[] { section, notes, attribute },
            text => Assert.DoesNotContain("arrives with a later change", text, Ordinal));
        Assert.DoesNotContain("does not call it yet", attribute, Ordinal);
        Assert.All(new[] { section, notes, attribute }, text => Assert.Contains("is not caught", text, Ordinal));
        Assert.All(new[] { section, attribute }, text => Assert.Contains("refuses the request", text, Ordinal));
        Assert.All(
            new[] { section, notes, attribute },
            text => Assert.Contains("trusted application text", text, Ordinal));
    }
}
