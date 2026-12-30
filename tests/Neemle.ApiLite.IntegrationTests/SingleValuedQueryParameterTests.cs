using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SingleValuedQueryParameterTests
{

    [Fact(DisplayName = "a single-valued multi parameter is published as a plain value, not an array of one")]
    public void A_single_valued_parameter_is_published_as_a_plain_value()
    {
        var doc = OpenApi("""[Get("things")]""",
            """Read([ApiParam("which phase", Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)""");

        Assert.Contains(
            """{\"name\":\"phase\",\"in\":\"query\",\"description\":\"which phase\",\"required\":false,\"schema\":{\"type\":\"string\"}}""",
            doc, StringComparison.Ordinal);
        Assert.DoesNotContain("""\"schema\":{\"type\":\"array""", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an undeclared multi parameter still publishes the array it always did")]
    public void An_undeclared_multi_parameter_is_unchanged()
    {
        var doc = OpenApi("""[Get("things")]""",
            "Read(System.Collections.Generic.IReadOnlyList<string> tag)");

        Assert.Contains(
            """{\"name\":\"tag\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a single-valued parameter's value constraints move off `items` onto its own schema")]
    public void A_single_valued_parameters_constraints_move_onto_its_own_schema()
    {
        var doc = OpenApi("""[Get("things")]""", """
            Read([ApiParam("which phase", Single = true, Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)
            """);

        Assert.Contains("""\"schema\":{\"type\":\"string\",\"enum\":[\"open\",\"closed\"]}""",
            doc, StringComparison.Ordinal);
        Assert.DoesNotContain("items", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the published shape and the emitted guard come from ONE declaration, so neither can appear without the other")]
    public void The_shape_and_the_guard_move_together()
    {
        const string single =
            """Read([ApiParam("which phase", Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)""";
        const string plain = "Read(System.Collections.Generic.IReadOnlyList<string> phase)";

        Assert.Contains("""\"schema\":{\"type\":\"string\"}""", OpenApi("""[Get("things")]""", single), StringComparison.Ordinal);
        Assert.Contains("phase.Count > 1", Endpoints("""[Get("things")]""", single), StringComparison.Ordinal);

        Assert.Contains("""\"schema\":{\"type\":\"array""", OpenApi("""[Get("things")]""", plain), StringComparison.Ordinal);
        Assert.DoesNotContain("phase.Count > 1", Endpoints("""[Get("things")]""", plain), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a single-valued parameter refuses the second occurrence the document says it will not take")]
    [InlineData("", 200)]
    [InlineData("?phase=open", 200)]
    [InlineData("?phase=open&phase=closed", 400)]
    [InlineData("?phase=open&phase=open", 400)]
    public async Task A_single_valued_parameter_refuses_a_repeat(string query, int status)
    {
        var run = await Invoke(
            """Read([ApiParam("which phase", Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)""",
            query);

        Assert.Equal(status, run.Status);
    }

    [Fact(DisplayName = "the repeat refusal names the parameter, says no occurrence wins and that it was refused rather than guessed")]
    public async Task The_repeat_refusal_names_the_parameter_and_the_reason()
    {
        var run = await Invoke(
            """Read([ApiParam("which phase", Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)""",
            "?phase=open&phase=closed");

        Assert.Equal(400, run.Status);
        Assert.Contains("phase was supplied more than once and takes a single value", run.Body, StringComparison.Ordinal);
        Assert.Contains("Which occurrence wins is not defined", run.Body, StringComparison.Ordinal);
        Assert.Contains("refused rather than guessed", run.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a repeat is refused as a repeat, not as a bad value")]
    public async Task A_repeat_is_reported_as_a_repeat()
    {
        var run = await Invoke(
            """Read([ApiParam("which phase", Single = true, Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)""",
            "?phase=zzz&phase=zzz");

        Assert.Equal(400, run.Status);
        Assert.Contains("more than once", run.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("must be one of", run.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the one occurrence a single-valued parameter does accept is still checked")]
    [InlineData("?phase=open", 200)]
    [InlineData("?phase=zzz", 400)]
    public async Task The_single_accepted_occurrence_is_still_checked(string query, int status)
    {
        var run = await Invoke(
            """Read([ApiParam("which phase", Single = true, Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)""",
            query);

        Assert.Equal(status, run.Status);
    }

    [Theory(DisplayName = "Single on a parameter that cannot repeat is APILITE012, not a decoration")]
    [InlineData("""Read([ApiParam("a name", Single = true)] string? name)""")]
    [InlineData("""Read([ApiParam("how many", Single = true)] int? size)""")]
    [InlineData("""Read([ApiParam("an id", Single = true)] System.Guid? id)""")]
    public void Single_where_nothing_can_repeat_is_a_build_error(string signature)
    {
        var reported = Assert.Single(Diagnose(Probe("""[Get("things")]""", signature)), d => d.Id == "APILITE012");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("at most ONE occurrence", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Single on a route token is APILITE012 — a path segment is one segment")]
    public void Single_on_a_route_token_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things/{id}")]""", """Read([ApiParam("the thing", Single = true)] string id)""")),
            d => d.Id == "APILITE012");

        Assert.Contains("at most ONE occurrence", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an arity-only declaration needs no prose, which is what keeps the MCP hint the single home for it")]
    public void An_arity_only_declaration_needs_no_description()
    {
        var diagnostics = Diagnose(Probe("""[Get("things")]""",
            "Read([ApiParam(Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)"));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "a VALUE constraint without prose is still APILITE012 — the exception is arity, not description")]
    public void A_value_constraint_without_a_description_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam(Values = new[] { "open", "closed" })] string? phase)""")),
            d => d.Id == "APILITE012");

        Assert.Contains("constrains what VALUES are accepted", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an [ApiParam] that says nothing at all is APILITE012")]
    public void A_declaration_that_says_nothing_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""", "Read([ApiParam] string? phase)")),
            d => d.Id == "APILITE012");

        Assert.Contains("says nothing", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an arity-only declaration publishes no description field at all, rather than an empty one")]
    public void An_arity_only_declaration_publishes_no_description()
    {
        var doc = OpenApi("""[Get("things")]""",
            "Read([ApiParam(Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)");

        Assert.Contains("""{\"name\":\"phase\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"string\"}}""",
            doc, StringComparison.Ordinal);
        Assert.DoesNotContain("""\"in\":\"query\",\"description\":""", doc, StringComparison.Ordinal);
    }

    private sealed record Response(int Status, string Body);

    private static async Task<Response> Invoke(string signature, string query)
    {
        var assembly = EmitProbe(ProbeSource("""[Get("things")]""", signature));

        var endpointsType = assembly.GetTypes().Single(t =>
            t.Namespace == "Neemle.ApiLite.Generated" && t.Name.EndsWith("Endpoints", StringComparison.Ordinal));

        var builder = new CollectingEndpointRouteBuilder(
            new ServiceCollection().AddLogging().AddRouting().BuildServiceProvider());
        endpointsType.GetMethod("MapApi", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [builder]);

        var endpoint = builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/api/v1/things");

        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddSingleton<IAdmissionStage, OpenAdmissionStage>().BuildServiceProvider(),
        };
        ctx.Request.Method = "GET";
        ctx.Request.Path = "/api/v1/things";
        ctx.Request.QueryString = new QueryString(query);

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Response(ctx.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    private sealed class CollectingEndpointRouteBuilder(IServiceProvider sp) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();
        public IServiceProvider ServiceProvider { get; } = sp;
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }

    private static readonly Dictionary<string, Assembly> Emitted = [];
    private static int _probeSequence;

    private static Assembly EmitProbe(string source)
    {
        if (Emitted.TryGetValue(source, out var cached)) return cached;

        var name = "SingleValuedProbe" + System.Threading.Interlocked.Increment(ref _probeSequence);
        var compilation = GeneratorCompileHarness.Compiles(
            CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage())));

        return Emitted[source] = Assembly.Load(stream.ToArray());
    }

    private static string ProbeSource(string actionAttributes, string signature) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace SingleValuedProbe;

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private static string Probe(string actionAttributes, string signature) => ProbeSource(actionAttributes, signature);

    private static string Endpoints(string actionAttributes, string signature) =>
        Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", Probe(actionAttributes, signature));

    private static string OpenApi(string actionAttributes, string signature) =>
        Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", Probe(actionAttributes, signature));

    private static Diagnostic[] Diagnose(string source)
    {
        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diagnostics);
        return diagnostics.ToArray();
    }

    private static string Generate(IIncrementalGenerator generator, string fileName, string source)
    {
        GeneratorCompileHarness.NewDriver(generator)
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(fileName, StringComparison.Ordinal))
            .Select(t => t.ToString()));
        Assert.False(string.IsNullOrWhiteSpace(text), $"the generator produced no {fileName}");
        return text;
    }

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compiles(
        CSharpCompilation.Create(
            "SingleValuedProbe",
            [CSharpSyntaxTree.ParseText(source)],
            References,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

    private static readonly MetadataReference[] References = BuildReferences();

    private static MetadataReference[] BuildReferences()
    {
        Type[] required =
        [
            typeof(object),
            typeof(Neemle.ApiLite.ApiControllerAttribute),
            typeof(Neemle.ApiLite.ApiParamAttribute),
            typeof(Neemle.ApiLite.ApiParamChecks),
            typeof(Neemle.ApiLite.IAuthenticator),
            typeof(IResult),
            typeof(Results),
            typeof(Microsoft.AspNetCore.Routing.RouteData),
            typeof(Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions),
            typeof(Microsoft.AspNetCore.Http.HttpContext),
            typeof(Microsoft.AspNetCore.Http.IQueryCollection),
            typeof(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions),
            typeof(Microsoft.Extensions.Primitives.StringValues),
            typeof(System.Linq.Enumerable),
            typeof(Neemle.ApiLite.ApiHelpers),
        ];
        _ = required.Length;

        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();
    }
}
