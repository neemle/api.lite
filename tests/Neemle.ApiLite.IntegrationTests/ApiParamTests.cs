using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ApiParamTests
{

    [Fact(DisplayName = "[ApiParam] targets parameters and PROPERTIES — a body shape's member — and nothing else")]
    public void The_attribute_targets_parameters_and_properties_only()
    {
        var usage = typeof(Neemle.ApiLite.ApiParamAttribute).GetCustomAttribute<AttributeUsageAttribute>();

        Assert.NotNull(usage);
        Assert.Equal(AttributeTargets.Parameter | AttributeTargets.Property, usage!.ValidOn);
        Assert.False(usage.AllowMultiple);
    }

    [Fact(DisplayName = "the vocabulary is exactly the enforced one, and carries no Default key")]
    public void The_vocabulary_is_exactly_the_enforceable_one()
    {
        var declared = typeof(Neemle.ApiLite.ApiParamAttribute)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["Description", "Format", "MaxLength", "Maximum", "MinLength", "Minimum", "NumbersFrom", "Single",
             "Values", "ValuesFrom"],
            declared);

        Assert.DoesNotContain("Default", declared);
    }

    [Fact(DisplayName = "the facts are held under neutral names, not OpenAPI-shaped strings")]
    public void The_facts_are_held_under_neutral_names()
    {
        var values = typeof(Neemle.ApiLite.ApiParamAttribute).GetProperty("Values");
        var minimum = typeof(Neemle.ApiLite.ApiParamAttribute).GetProperty("Minimum");

        Assert.Equal(typeof(string[]), values!.PropertyType);
        Assert.Equal(typeof(double), minimum!.PropertyType);
    }

    [Fact(DisplayName = "a described query parameter carries its description into the document")]
    public void A_described_query_parameter_carries_its_description()
    {
        var doc = OpenApi("""[Get("things")]""",
            """Read([ApiParam("which things to return")] string? kind)""");

        Assert.Contains(
            """{\"name\":\"kind\",\"in\":\"query\",\"description\":\"which things to return\",\"required\":false,\"schema\":{\"type\":\"string\"}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a route token is a parameter too and carries the same description")]
    public void A_route_token_carries_its_description()
    {
        var doc = OpenApi("""[Get("things/{id}")]""",
            """Read([ApiParam("the thing to read")] string id)""");

        Assert.Contains(
            """{\"name\":\"id\",\"in\":\"path\",\"description\":\"the thing to read\",\"required\":true,\"schema\":{\"type\":\"string\"}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an enumerated parameter publishes its accepted values")]
    public void An_enumerated_parameter_publishes_its_values()
    {
        var doc = OpenApi("""[Get("things")]""",
            """Read([ApiParam("phase", Values = new[] { "open", "closed" })] string? phase)""");

        Assert.Contains("""\"schema\":{\"type\":\"string\",\"enum\":[\"open\",\"closed\"]}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a repeated parameter's constraints go on ITEMS, because they describe one occurrence")]
    public void A_repeated_parameters_constraints_go_on_items()
    {
        var doc = OpenApi("""[Get("things")]""",
            """Read([ApiParam("tags", Values = new[] { "a", "b" })] System.Collections.Generic.IReadOnlyList<string> tag)""");

        Assert.Contains(
            """\"schema\":{\"type\":\"array\",\"items\":{\"type\":\"string\",\"enum\":[\"a\",\"b\"]}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "length, range and format bounds all reach the schema")]
    public void Length_range_and_format_all_reach_the_schema()
    {
        var doc = OpenApi("""[Get("things")]""", """
            Read([ApiParam("name", MinLength = 2, MaxLength = 40)] string? name,
                 [ApiParam("size", Minimum = 1, Maximum = 200)] int? size,
                 [ApiParam("owner", Format = "uuid")] string? owner)
            """);

        Assert.Contains("""\"schema\":{\"type\":\"string\",\"minLength\":2,\"maxLength\":40}""", doc, StringComparison.Ordinal);
        Assert.Contains("""\"schema\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":200}""", doc, StringComparison.Ordinal);
        Assert.Contains("""\"schema\":{\"type\":\"string\",\"format\":\"uuid\"}""", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an undescribed parameter emits byte-for-byte what an undescribed parameter always emitted")]
    public void An_undescribed_parameter_is_unchanged()
    {
        var doc = OpenApi("""[Get("things/{id}")]""",
            "Read(string id, string? q, System.Collections.Generic.IReadOnlyList<string> tag)");

        Assert.Contains("""{\"name\":\"id\",\"in\":\"path\",\"required\":true,\"schema\":{\"type\":\"string\"}}""", doc, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"q\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"string\"}}""", doc, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"tag\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}}""", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("""\"in\":\"query\",\"description\":""", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("""\"in\":\"path\",\"description\":""", doc, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an enumerated query parameter refuses a value outside the published set")]
    [InlineData("?phase=open", 200, "")]
    [InlineData("?phase=CLOSED", 400, "phase must be one of: open, closed")]
    [InlineData("?phase=%20open%20", 400, "phase must be one of: open, closed")]
    [InlineData("", 200, "")]
    [InlineData("?phase=nope", 400, "phase must be one of: open, closed")]
    [InlineData("?phase=", 400, "phase must be one of: open, closed")]
    public async Task An_enumerated_query_parameter_is_enforced(string query, int status, string message)
    {
        var run = await Invoke(
            """Read([ApiParam("which phase", Values = new[] { "open", "closed" })] string? phase)""",
            "/api/v1/things", query);

        Assert.Equal(status, run.Status);
        if (message.Length > 0) Assert.Equal("{\"error\":\"" + message + "\"}", run.Body);
    }

    [Theory(DisplayName = "a repeated parameter is checked per occurrence, not once for the list")]
    [InlineData("?tag=a&tag=b", 200)]
    [InlineData("?tag=a&tag=zzz", 400)]
    [InlineData("", 200)]
    public async Task A_repeated_parameter_is_checked_per_occurrence(string query, int status)
    {
        var run = await Invoke(
            """Read([ApiParam("tags", Values = new[] { "a", "b" })] System.Collections.Generic.IReadOnlyList<string> tag)""",
            "/api/v1/things", query);

        Assert.Equal(status, run.Status);
    }

    [Theory(DisplayName = "length bounds are enforced")]
    [InlineData("?name=ab", 200, "")]
    [InlineData("?name=a", 400, "name must be at least 2 characters")]
    [InlineData("?name=abcdef", 400, "name must be at most 5 characters")]
    public async Task Length_bounds_are_enforced(string query, int status, string message)
    {
        var run = await Invoke(
            """Read([ApiParam("a name", MinLength = 2, MaxLength = 5)] string? name)""",
            "/api/v1/things", query);

        Assert.Equal(status, run.Status);
        if (message.Length > 0) Assert.Equal("{\"error\":\"" + message + "\"}", run.Body);
    }

    [Theory(DisplayName = "numeric bounds are enforced")]
    [InlineData("?size=1", 200, "")]
    [InlineData("?size=200", 200, "")]
    [InlineData("?size=0", 400, "size must be at least 1")]
    [InlineData("?size=201", 400, "size must be at most 200")]
    [InlineData("?size=abc", 400, "query parameter 'size' must be a valid int")]
    public async Task Numeric_bounds_are_enforced(string query, int status, string message)
    {
        var run = await Invoke(
            """Read([ApiParam("how many", Minimum = 1, Maximum = 200)] int? size)""",
            "/api/v1/things", query);

        Assert.Equal(status, run.Status);
        if (message.Length > 0) Assert.Equal("{\"error\":\"" + message + "\"}", run.Body);
    }

    [Theory(DisplayName = "a declared format is enforced with the same parse the matching CLR type binds with")]
    [InlineData("uuid", "?v=8e2d0f1a-1111-2222-3333-444455556666", 200)]
    [InlineData("uuid", "?v=not-a-uuid", 400)]
    [InlineData("date", "?v=2026-08-04", 200)]
    [InlineData("date", "?v=2026-13-99", 400)]
    [InlineData("date-time", "?v=2026-08-04T10:00:00Z", 200)]
    [InlineData("date-time", "?v=yesterday", 400)]
    public async Task A_declared_format_is_enforced(string format, string query, int status)
    {
        var run = await Invoke(
            $$"""Read([ApiParam("a value", Format = "{{format}}")] string? v)""",
            "/api/v1/things", query);

        Assert.Equal(status, run.Status);
    }

    [Theory(DisplayName = "a route token's constraint is enforced too")]
    [InlineData("/api/v1/things/open", 200)]
    [InlineData("/api/v1/things/nope", 400)]
    public async Task A_route_tokens_constraint_is_enforced(string path, int status)
    {
        var run = await Invoke(
            """Read([ApiParam("which", Values = new[] { "open", "closed" })] string id)""",
            path, "", route: """[Get("things/{id}")]""", pattern: "/api/v1/things/{id}");

        Assert.Equal(status, run.Status);
    }

    [Fact(DisplayName = "an unconstrained parameter emits no check at all")]
    public void An_unconstrained_parameter_emits_no_check()
    {
        var code = Endpoints("""[Get("things")]""",
            """Read([ApiParam("just documentation")] string? q)""");

        Assert.DoesNotContain("ApiParamChecks", code, StringComparison.Ordinal);
        Assert.DoesNotContain("__cv_q", code, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[ApiParam] where no generator reads it is APILITE011, not a silent no-op")]
    [InlineData("""Read([CurrentUser][ApiParam("who")] System.Guid userId)""", "authenticator")]
    [InlineData("""Read([ApiParam("the request")] HttpContext ctx)""", "request itself")]
    [InlineData("""Create([ApiParam("the body")] ApiParamProbe.Payload dto)""", "REQUEST BODY")]
    public void An_unreadable_declaration_is_a_build_error(string signature, string expected)
    {
        var verb = signature.StartsWith("Create", StringComparison.Ordinal) ? """[Post("things")]""" : """[Get("things")]""";
        var reported = Assert.Single(Diagnose(Probe(verb, signature)), d => d.Id == "APILITE011");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declaration on a method with no verb attribute is APILITE011")]
    public void A_declaration_on_a_non_action_is_a_build_error()
    {
        var source = """
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace ApiParamProbe;

            [ApiController(Versioned = true)]
            public class ProbeController
            {
                public string Helper([ApiParam("not an action parameter")] string q) => q;
            }
            """;

        var reported = Assert.Single(Diagnose(source), d => d.Id == "APILITE011");
        Assert.Contains("no [Get]/[Post]/[Put]/[Delete]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declaration outside any [ApiController] is APILITE011 — the check does not depend on the controller walk finding it")]
    public void A_declaration_outside_a_controller_is_a_build_error()
    {
        var source = """
            using Neemle.ApiLite;

            namespace ApiParamProbe;

            public class NotAController
            {
                public string Anything([ApiParam("nowhere near a route")] string q) => q;
            }
            """;

        var reported = Assert.Single(Diagnose(source), d => d.Id == "APILITE011");
        Assert.Contains("no [ApiController]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a constraint the parameter's type cannot carry is APILITE012")]
    [InlineData("""Read([ApiParam("n", Values = new[] { "a" })] int? n)""", "describe TEXT")]
    [InlineData("""Read([ApiParam("n", MaxLength = 3)] System.Guid? n)""", "describe TEXT")]
    [InlineData("""Read([ApiParam("s", Minimum = 1)] string? s)""", "describe a NUMBER")]
    [InlineData("""Read([ApiParam("s", Format = "phone")] string? s)""", "has no check behind it")]
    [InlineData("""Read([ApiParam("")] string? s)""", "says nothing")]
    public void An_unsupported_constraint_is_a_build_error(string signature, string expected)
    {
        var reported = Assert.Single(Diagnose(Probe("""[Get("things")]""", signature)), d => d.Id == "APILITE012");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Guid route token takes a description but refuses a text constraint the binder already decides")]
    public void A_guid_route_token_refuses_a_text_constraint()
    {
        var described = Diagnose(Probe("""[Get("things/{id}")]""",
            """Read([ApiParam("the thing")] System.Guid id)"""));
        Assert.DoesNotContain(described, d => d.Severity == DiagnosticSeverity.Error);

        var constrained = Diagnose(Probe("""[Get("things/{id}")]""",
            """Read([ApiParam("the thing", MinLength = 4)] System.Guid id)"""));
        Assert.Contains(constrained, d => d.Id == "APILITE012");
    }

    [Fact(DisplayName = "a plain documented query parameter raises nothing")]
    public void A_plain_documented_parameter_raises_nothing()
    {
        var diagnostics = Diagnose(Probe("""[Get("things")]""",
            """Read([ApiParam("perfectly ordinary")] string? q)"""));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    private sealed record Response(int Status, string Body);

    private static async Task<Response> Invoke(
        string signature, string path, string query,
        string route = """[Get("things")]""", string pattern = "/api/v1/things")
    {
        var assembly = EmitProbe(ExecutableProbe(route, signature));

        var endpointsType = assembly.GetTypes().Single(t =>
            t.Namespace == "Neemle.ApiLite.Generated" && t.Name.EndsWith("Endpoints", StringComparison.Ordinal));

        var builder = new CollectingEndpointRouteBuilder(
            new ServiceCollection().AddLogging().AddRouting().BuildServiceProvider());
        endpointsType.GetMethod("MapApi", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [builder]);

        var endpoint = builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == pattern);

        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddSingleton<IAdmissionStage, OpenAdmissionStage>().BuildServiceProvider(),
        };
        ctx.Request.Method = "GET";
        ctx.Request.Path = path;
        ctx.Request.QueryString = new QueryString(query);
        foreach (var p in endpoint.RoutePattern.Parameters)
            ctx.Request.RouteValues[p.Name] = path.Split('/').Last();

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Response(ctx.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    private static readonly Dictionary<string, Assembly> Emitted = [];
    private static int _probeSequence;

    private static Assembly EmitProbe(string source)
    {
        if (Emitted.TryGetValue(source, out var cached)) return cached;

        var name = "ApiParamProbe" + System.Threading.Interlocked.Increment(ref _probeSequence);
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

    private sealed class CollectingEndpointRouteBuilder(IServiceProvider sp) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();
        public IServiceProvider ServiceProvider { get; } = sp;
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }

    private const string Payload = """
        public sealed class Payload
        {
            public string? Name { get; set; }
        }

        public partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext
        {
        }
        """;

    private static string Probe(string actionAttributes, string signature) =>
        ExecutableProbe(actionAttributes, signature) + "\n" + Payload;

    private static string ExecutableProbe(string actionAttributes, string signature) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ApiParamProbe;

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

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
            "ApiParamProbe",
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
            typeof(System.Text.Json.Serialization.JsonSerializerContext),
        ];
        _ = required.Length;

        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();
    }
}
