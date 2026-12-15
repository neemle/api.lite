using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;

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
}
