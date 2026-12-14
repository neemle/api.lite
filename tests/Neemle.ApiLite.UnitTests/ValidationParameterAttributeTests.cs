using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationParameterAttributeTests
{
    private const string Id = "APILITE049";

    private const string SourcePath = "/proj/Probe.cs";

    private const string Validators = "ApiLite.Validators.g.cs";

    private const string Usings =
        "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private static readonly (string Name, string Written, string Type)[] Attributes =
    [
        ("Required", "Required", "string"),
        ("Email", "Email", "string"),
        ("MinLength", "MinLength(2)", "string"),
        ("MaxLength", "MaxLength(5)", "string"),
        ("Minimum", "Minimum(1)", "int"),
        ("Maximum", "Maximum(9)", "int"),
        ("OneOf", "OneOf(\"a\", \"b\", \"c\")", "string"),
    ];

    private static GeneratorCompileHarness.Outcome Generate(params string[] sources)
    {
        var trees = sources.Select((source, i) => GeneratorCompileHarness.Parse(
            Usings + source, path: i == 0 ? SourcePath : $"/proj/Part{i}.cs"));
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationParameter_" + Guid.NewGuid().ToString("N"), trees, GeneratorCompileHarness.PlatformReferences());
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static string TextAt(GeneratorCompileHarness.Outcome run, Diagnostic diagnostic) =>
        run.Output.SyntaxTrees.Single(t => t.FilePath == diagnostic.Location.GetLineSpan().Path).GetText()
            .ToString(diagnostic.Location.SourceSpan);

    public static TheoryData<string, string> Declared()
    {
        var data = new TheoryData<string, string>();
        foreach (var shape in new[] { "record", "record struct", "class", "struct" })
            foreach (var attribute in Attributes) data.Add(shape, attribute.Name);
        return data;
    }

    [Theory(DisplayName = "[SEC][UC-025] a validation attribute on a primary-constructor parameter is one Error")]
    [MemberData(nameof(Declared))]
    public void A_parameter_attribute_is_one_error(string shape, string name)
    {
        var (_, written, type) = Attributes.Single(a => a.Name == name);

        var run = Generate($"public {shape} Body([{written}] {type} Value, string Other, string Third);");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(written, TextAt(run, diagnostic));
        var message = diagnostic.GetMessage();
        Assert.Contains($"The [{name}] on parameter 'Value' of 'Body' checks nothing", message, Ordinal);
        Assert.Contains($"write [property: {name}(...)]", message, Ordinal);
        Assert.Equal("", run.Text(Validators));
    }

    [Fact(DisplayName = "[SEC][UC-025] a generic type and a nested type are reported, once for each attribute")]
    public void Generic_and_nested_types_are_reported()
    {
        var run = Generate("""
            public record Generic<T>([Required] T Value);
            public class Outer
            {
                public record Inner([MaxLength(3)] string A, [OneOf("x", "y", "z")] string B, string C);
            }
            public sealed record Both([Required, Email] string A, [param: MinLength(2)] string B, string C);
            """);

        Assert.All(run.Diagnostics, d => Assert.Equal(Id, d.Id));
        Assert.Equal(
            ["Email/A/Both", "MaxLength/A/Inner", "MinLength/B/Both", "OneOf/B/Inner", "Required/A/Both",
                "Required/Value/Generic<T>"],
            run.Diagnostics.Select(Named).Order(StringComparer.Ordinal));
    }

    private static string Named(Diagnostic diagnostic)
    {
        var parts = System.Text.RegularExpressions.Regex.Match(
            diagnostic.GetMessage(), @"^The \[(\w+)\] on parameter '([^']+)' of '([^']+)'");
        return $"{parts.Groups[1].Value}/{parts.Groups[2].Value}/{parts.Groups[3].Value}";
    }

    [Fact(DisplayName = "a type that also has a property rule keeps its validator, which reads no parameter")]
    public void A_type_with_another_rule_keeps_its_validator()
    {
        var run = Generate(
            "public sealed record Body([Required] string A, [property: Required] string B, string C);");

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
        var generated = GeneratorCompileHarness.Flat(run.Text(Validators));
        Assert.Contains("d.B", generated, Ordinal);
        Assert.DoesNotContain("d.A", generated, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a partial type is reported once, whichever of its parts is read")]
    public void A_partial_type_is_reported_once()
    {
        var run = Generate(
            "public partial record Body([Required] string A, string B, string C);",
            "public partial record Body { [MaxLength(3)] public string? D { get; set; } }");

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
    }

    [Fact(DisplayName = "[SEC][UC-025] a file type is reported beside another file type of the same name")]
    public void File_types_of_one_name_are_each_read()
    {
        var run = Generate(
            "file sealed class Body { [Required] private string? Hidden { get; set; } }",
            "file record Body([Required] string A, string B, string C);");

        Assert.Equal(["APILITE032", Id], run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the [property:] form is silent and its rule is written")]
    public void The_property_form_is_silent_and_checked()
    {
        var members = string.Join(", ", Attributes.Select(
            (a, i) => $"[property: {a.Written}] {a.Type} V{i}"));

        var run = Generate($"public sealed record Body({members});");

        Assert.Empty(run.Diagnostics);
        var generated = GeneratorCompileHarness.Flat(run.Text(Validators));
        for (var i = 0; i < Attributes.Length; i++) Assert.Contains($"d.V{i}", generated, Ordinal);
    }

    [Fact(DisplayName = "an explicit constructor, a method parameter and another attribute are not reported")]
    public void Other_parameters_are_not_reported()
    {
        var run = Generate("""
            public sealed class Explicit
            {
                public Explicit([Required] string a) { }
                public void Act([Required] string b) { }
                [MaxLength(3)] public string? Read { get; set; }
            }
            public sealed record Plain([System.ComponentModel.Description("a")] string A, string B, string C);
            """);

        Assert.Empty(run.Diagnostics);
        Assert.Contains("d.Read", run.Text(Validators), Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a REST body with a parameter attribute is reported")]
    public void A_rest_body_is_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationParameterRest",
            Usings + """
            public sealed record Paint([OneOf("a", "b", "c")] string Color, string Name, string Note);
            public sealed record Seen(string Result);
            [ApiController("paints")]
            public sealed class PaintsController
            {
                [Post("one")]
                public System.Threading.Tasks.Task<Outcome<Seen>> Create(Paint body) =>
                    System.Threading.Tasks.Task.FromResult(Outcome<Seen>.Ok(new Seen("x")));
            }
            """,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
    }

    private const string McpSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxParameter
        {
            public sealed record Paint([OneOf("a", "b", "c")] string Color, string Name, string Note);

            public sealed class Thing
            {
                public string Seen { get; set; } = "";
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Seen;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("paint.set", Description = "set a paint", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Paint body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "painted" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);

                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    [Fact(DisplayName = "[SEC][UC-025] an MCP body with a parameter attribute is reported")]
    public void An_mcp_body_is_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationParameterMcp", McpSource, GeneratorCompileHarness.ShippedReferences());

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());

        Assert.Equal(Id, Assert.Single(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error).Id);
    }
}
