using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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

    private const string ToolRoute = "tools/call paint.set";

    private const string Controller = "[ApiController(\"paints\")] public sealed class Tools";

    private const string Plain = "public sealed class Tools";

    private const string Tool = "[McpTool(\"paint.set\")]";

    private const string Verb = "[Get(\"v\")]";

    private const string Both = Verb + Tool;

    private const string Targeted = "[property: MaxLength(2)] string q";

    private const string ForeignAttribute =
        "public sealed class MaxLengthAttribute(int length) : System.Attribute { public int Length => length; }\n";

    private const string Host = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Gateway;
        [McpToolHost]
        public sealed partial class ToolHost { }

        """;

    private const string NoHost = "namespace Gateway;\npublic sealed class ToolHost { }\n";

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

    [Theory(DisplayName = "[SEC][UC-025] a property: or field: target on a parameter of an action or a tool is one "
            + "Error")]
    [InlineData(Verb, Targeted, Controller, "q", RestRoute)]
    [InlineData("[Post(\"v\")]", "[field: Required] Paint body", Controller, "body", RestRoute)]
    [InlineData(Tool, Targeted, Plain, "q", ToolRoute)]
    [InlineData(Both, Targeted, Controller, "q", RestRoute)]
    [InlineData(Verb, "[Required][property: MaxLength(2)] string q", Controller, "q", RestRoute)]
    [InlineData(Tool, "[Required][property: MaxLength(2)] string q", Plain, "q", ToolRoute)]
    public void An_ignored_target_is_reported_once(
        string attributes, string parameters, string head, string name, string route)
    {
        var run = Generate(Method(attributes, parameters, head));

        AssertReported(Assert.Single(run.Diagnostics), name, route);
    }

    [Theory(DisplayName = "[SEC][UC-025] a targeted attribute of another library with the same short name is not "
            + "reported")]
    [InlineData(Verb, Controller, "property")]
    [InlineData(Tool, Plain, "field")]
    public void A_foreign_attribute_is_not_reported(string attributes, string head, string target)
    {
        var method = Method(attributes, $"[{target}: MaxLength(2)] string q", head);

        Assert.Empty(Generate(method + ForeignAttribute).Diagnostics);
    }

    [Theory(DisplayName = "a targeted attribute on a method that is neither an action nor a tool is not reported")]
    [InlineData("", Controller)]
    [InlineData("", Plain)]
    [InlineData(Verb, Plain)]
    [InlineData("[System.Obsolete]", Controller)]
    public void A_targeted_attribute_on_another_method_is_not_reported(string attributes, string head) =>
        Assert.Empty(Generate(Method(attributes, Targeted, head)).Diagnostics);

    [Theory(DisplayName = "[SEC][UC-025] an ignored target on either part of a partial method is one Error")]
    [InlineData(Tool, "string q", "", Targeted, ToolRoute)]
    [InlineData("", Targeted, Tool, "string q", ToolRoute)]
    [InlineData(Tool, Targeted, "", Targeted, ToolRoute)]
    [InlineData(Verb, "string q", Tool, Targeted, RestRoute)]
    [InlineData(Tool, Targeted, Verb, "string q", RestRoute)]
    public void An_ignored_target_on_a_partial_method_is_reported(
        string declared, string declaredParameter, string implemented, string implementedParameter, string route)
    {
        var run = Generate($$"""
            [ApiController("paints")]
            public sealed partial class Tools
            {
                {{declared}}
                public partial Task<Outcome<string>> Set({{declaredParameter}});

                {{implemented}}
                public partial Task<Outcome<string>> Set({{implementedParameter}}) => {{Done}};
            }
            """);

        AssertReported(Assert.Single(run.Diagnostics), "q", route);
    }

    private static CSharpCompilation Library(string source)
    {
        var library = GeneratorCompileHarness.Compile(
            "ValidationToolLibrary", Head + source, GeneratorCompileHarness.ShippedReferences());
        Assert.Empty(library.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return library;
    }

    private static MetadataReference Image(Compilation library)
    {
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static CSharpCompilation Consumer(string source, MetadataReference library) =>
        GeneratorCompileHarness.Compile(
            "ValidationToolConsumer", source, [.. GeneratorCompileHarness.ShippedReferences(), library]);

    private static GeneratorCompileHarness.Outcome Consume(
        string source, MetadataReference library, BuildProperties? properties = null) =>
        GeneratorCompileHarness.Run(
            Consumer(source, library), properties ?? BuildProperties.None,
            new ApiGenerator(), new ValidationGenerator());

    private static string Offending => Method(Tool, "[MaxLength(2)] string q");

    private static void AssertReferenced(Diagnostic diagnostic, string assembly)
    {
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Location.None, diagnostic.Location);
        Assert.StartsWith(
            $"Parameter 'q' of action 'Probe.Tools.Set (assembly {assembly})' (route '{ToolRoute}') carries",
            diagnostic.GetMessage(), Ordinal);
        Assert.EndsWith("; fix that assembly or remove the reference", diagnostic.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] a tool of a referenced library is reported at the host, once and without a "
            + "location")]
    [InlineData(Tool, Plain, false)]
    [InlineData(Both, Controller, false)]
    [InlineData(Tool, Plain, true)]
    public void A_referenced_tool_is_reported(string attributes, string head, bool compilationReference)
    {
        var library = Library(Method(attributes, "[MaxLength(2)] string q", head));
        var reference = compilationReference ? library.ToMetadataReference() : Image(library);

        var run = Consume(Host, reference);

        Assert.Null(Assert.Single(run.Result.Results, r => r.Generator.GetGeneratorType() == typeof(ApiGenerator))
            .Exception);
        AssertReferenced(Assert.Single(run.Diagnostics), library.AssemblyName!);
    }

    [Fact(DisplayName = "[SEC][UC-025] a compilation without [McpToolHost] does not report the tools it references")]
    public void Without_a_host_nothing_is_reported() =>
        Assert.Empty(Consume(NoHost, Image(Library(Offending))).Diagnostics);

    [Theory(DisplayName = "a referenced tool with no registry attribute is not reported")]
    [InlineData("string q, Paint body")]
    [InlineData("[System.ComponentModel.DataAnnotations.MaxLength(2)] string q")]
    public void A_referenced_tool_without_a_registry_attribute_is_not_reported(string parameters) =>
        Assert.Empty(Consume(Host, Image(Library(Method(Tool, parameters)))).Diagnostics);

    [Fact(DisplayName = "[SEC][UC-025] the host's own tool and a referenced tool are each reported once")]
    public void A_host_and_a_referenced_tool_are_each_reported()
    {
        var own = $$"""
            public sealed class OwnTools
            {
                [McpTool("own.set")]
                public Task<Outcome<string>> Own([Required] string mine) => {{Done}};
            }
            """;

        var library = Library(Offending);

        var run = Consume(Host + own, Image(library));

        Assert.Equal(2, run.Diagnostics.Length);
        AssertReferenced(Assert.Single(run.Diagnostics, d => d.Location == Location.None), library.AssemblyName!);
        var local = Assert.Single(run.Diagnostics, d => d.Location != Location.None);
        Assert.Equal("mine", TextAt(local));
        Assert.StartsWith(
            "Parameter 'mine' of action 'Own' (route 'tools/call own.set') carries", local.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "a generator that stands down reads no referenced tool")]
    public void A_stood_down_build_reports_no_referenced_tool() =>
        Assert.Empty(Consume(Host, Image(Library(Offending)), PipelineFixture.StoodDown).Diagnostics);

    [Fact(DisplayName = "the read of referenced tools holds no symbol and is unchanged by an unrelated edit")]
    public void The_referenced_read_holds_no_symbol()
    {
        var compilation = Consumer(Host, Image(Library(Offending)));
        var driver = PipelineFixture.Driver(new ApiGenerator(), BuildProperties.None).RunGenerators(compilation);
        var held = PipelineFixture.AllSteps(driver).SelectMany(s => s.Outputs)
            .Select(o => PipelineFixture.Retained(o.Value));

        Assert.All(held, Assert.Null);

        driver = driver.RunGenerators(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }")));

        var read = Assert.Single(PipelineFixture.Read(driver, InertToolParameters.ReferencedStep));
        Assert.Equal(IncrementalStepRunReason.Unchanged, read.Reason);
    }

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
