using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationToolParameterTests
{
    private const string Id = "APILITE006";

    private const string Head = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Probe;
        public sealed record Paint(string Color, string Name, string Note);

        """;

    private const string RestRoute = "/api/v1/paints/v";

    private const string Done = "Task.FromResult(Outcome<string>.Ok(\"x\"))";

    private static GeneratorCompileHarness.Outcome Generate(string source, BuildProperties? properties = null) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "ValidationToolParameter", Head + source, GeneratorCompileHarness.PlatformReferences()),
            properties ?? BuildProperties.None, new ApiGenerator(), new ValidationGenerator());

    private static string Method(string attributes, string parameters, string head = "public sealed class Tools") =>
        $"{head}\n{{\n    {attributes}\n    public Task<Outcome<string>> Set({parameters}) => {Done};\n}}\n";

    private static void AssertReported(Diagnostic diagnostic, string parameter, string route)
    {
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith(
            $"Parameter '{parameter}' of action 'Set' (route '{route}') carries", diagnostic.GetMessage(), Ordinal);
    }

    private static string TextAt(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);

    [Theory(DisplayName = "[SEC][UC-025] a validation attribute on a parameter of an [McpTool] method is one Error, "
            + "whatever the parameter is bound from")]
    [InlineData("[MaxLength(2)] string q", "q")]
    [InlineData("[Required] System.Guid id", "id")]
    [InlineData("[Minimum(1)] int count", "count")]
    [InlineData("[Maximum(9)] long? size", "size")]
    [InlineData("[OneOf(\"a\", \"b\", \"c\")] string? mode", "mode")]
    [InlineData("[Email, MinLength(2)] string mail", "mail")]
    [InlineData("[Required] Paint body", "body")]
    [InlineData("[Required, CurrentUser] System.Guid userId", "userId")]
    [InlineData("[Required, CurrentPat] object? token", "token")]
    [InlineData("[Required] System.Threading.CancellationToken abort", "abort")]
    [InlineData("[Required] Microsoft.AspNetCore.Http.HttpContext http", "http")]
    public void A_tool_parameter_is_reported(string parameters, string name)
    {
        var run = Generate(Method("[McpTool(\"paint.set\")]", parameters));

        var diagnostic = Assert.Single(run.Diagnostics);
        AssertReported(diagnostic, name, "tools/call paint.set");
        Assert.Equal(name, TextAt(diagnostic));
    }

    [Fact(DisplayName = "[SEC][UC-025] each attributed parameter of a tool is reported once, the others are not")]
    public void Each_attributed_parameter_is_reported()
    {
        var run = Generate(Method(
            "[McpTool(\"paint.set\")]", "[Required] string first, string second, [MaxLength(3)] string third"));

        Assert.Equal(["first", "third"], run.Diagnostics.Select(TextAt).Order(StringComparer.Ordinal));
        Assert.All(run.Diagnostics, d => Assert.Equal(Id, d.Id));
    }

    [Theory(DisplayName = "[SEC][UC-025] a tool the REST path does not read is reported by its tool route")]
    [InlineData("[Get(\"v\")][McpTool(\"paint.set\")]", "public sealed class Tools")]
    [InlineData("[McpTool(\"paint.set\")]", "[ApiController(\"paints\")] public sealed class Tools")]
    [InlineData("[Get(\"v\")][McpTool(\"paint.set\")]", "[ApiController(\"paints\")] public sealed record Tools")]
    public void A_tool_outside_the_rest_path_is_reported(string attributes, string head)
    {
        var run = Generate(Method(attributes, "[Required] string q", head));

        AssertReported(Assert.Single(run.Diagnostics), "q", "tools/call paint.set");
    }

    [Fact(DisplayName = "[SEC][UC-025] a tool on a controller with no public constructor is reported: no endpoint "
            + "reads it")]
    public void A_tool_on_an_unconstructible_controller_is_reported()
    {
        var run = Generate("""
            [ApiController("paints")]
            public sealed class Tools
            {
                private Tools() { }
                [Get("v")][McpTool("paint.set")]
                public Task<Outcome<string>> Set([Required] string q) => Task.FromResult(Outcome<string>.Ok("x"));
            }
            """);

        Assert.Equal([Id, "APILITE050"], run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal));
        AssertReported(run.Diagnostics.Single(d => d.Id == Id), "q", "tools/call paint.set");
    }

    [Fact(DisplayName = "[SEC][UC-025] a method that is a REST action and a tool is reported once, by its REST route")]
    public void A_rest_action_and_a_tool_is_reported_once()
    {
        var run = Generate(Method(
            "[Get(\"v\")][McpTool(\"paint.set\")]", "[Required] string q",
            "[ApiController(\"paints\")] public sealed class Tools"));

        AssertReported(Assert.Single(run.Diagnostics), "q", RestRoute);
    }

    [Theory(DisplayName = "[SEC][UC-025] a partial method is one method: reported once, by the route it is read by")]
    [InlineData("[Get(\"v\")]", "[McpTool(\"paint.set\")]", RestRoute)]
    [InlineData("[McpTool(\"paint.set\")]", "[Get(\"v\")]", RestRoute)]
    [InlineData("", "[McpTool(\"paint.set\")]", "tools/call paint.set")]
    public void A_partial_method_is_reported_once(string declaration, string implementation, string route)
    {
        var run = Generate($$"""
            [ApiController("paints")]
            public sealed partial class Tools
            {
                {{declaration}}
                public partial Task<Outcome<string>> Set(string q);

                {{implementation}}
                public partial Task<Outcome<string>> Set([Required] string q) => {{Done}};
            }
            """);

        AssertReported(Assert.Single(run.Diagnostics), "q", route);
    }

    [Theory(DisplayName = "a tool with no validation attribute, and a method that is no tool, are not reported")]
    [InlineData("[McpTool(\"paint.set\")]", "string q, Paint body")]
    [InlineData("[McpTool(\"paint.set\")]", "[System.ComponentModel.Description(\"a\")] string q")]
    [InlineData("", "[Required] string q")]
    [InlineData("[System.Obsolete]", "[Required] string q")]
    public void Nothing_else_is_reported(string attributes, string parameters) =>
        Assert.Empty(Generate(Method(attributes, parameters)).Diagnostics);

    [Fact(DisplayName = "a generator that stands down reads no tool")]
    public void A_stood_down_build_is_silent()
    {
        var source = Method("[McpTool(\"paint.set\")]", "[Required] string q");

        Assert.Empty(Generate(source, PipelineFixture.StoodDown).Diagnostics);
        Assert.Single(Generate(source).Diagnostics);
    }

    [Fact(DisplayName = "[SEC][UC-025] the tool the MCP generator writes from such a method is refused by the "
            + "build")]
    public void A_generated_tool_is_reported()
    {
        var source = ValidationParameterAttributeTests.McpSource
            .Replace("[OneOf(\"a\", \"b\", \"c\")] string Color", "string Color", Ordinal)
            .Replace("Set(Paint body)", "Set([Required] Paint body)", Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationToolParameterMcp", source, GeneratorCompileHarness.ShippedReferences());

        var run = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ApiGenerator(), new ValidationGenerator());

        var diagnostic = Assert.Single(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        AssertReported(diagnostic, "body", "tools/call paint.set");
        Assert.Contains("paint.set", run.Text("ApiLite.McpTools.g.cs"), Ordinal);
    }
}
