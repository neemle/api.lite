using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class QueryBindingKindTests
{

    [Fact(DisplayName = "a nullable scalar parameter binds from the query string, not the body")]
    public void A_nullable_scalar_binds_from_the_query_string()
    {
        var code = Endpoints("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, string? q)");

        Assert.Contains("""var q = ctx.Request.Query.TryGetValue("q", out var __qv_q) ? __qv_q.ToString() : null;""", code, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonLiteHttp.ReadBodyAsync", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a complex parameter still binds from the JSON body")]
    public void A_complex_parameter_still_binds_from_the_body()
    {
        var code = Endpoints("""[Post("things")]""", "Create([CurrentUser] System.Guid userId, QueryBindingProbe.Payload dto)");

        Assert.Contains("JsonLiteHttp.ReadBodyAsync", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.Request.Query", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a route token still wins over the query kind, so no existing binding is reclassified")]
    public void A_route_token_still_wins_over_the_query_kind()
    {
        var code = Endpoints("""[Get("things/{id}")]""", "Read([CurrentUser] System.Guid userId, System.Guid id)");

        Assert.Contains("""ctx.Request.RouteValues["id"]""", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.Request.Query", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[CurrentUser] and HttpContext still win over the query kind")]
    public void CurrentUser_and_HttpContext_still_win_over_the_query_kind()
    {
        var code = Endpoints("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, HttpContext ctx)");

        Assert.DoesNotContain("ctx.Request.Query", code, StringComparison.Ordinal);
        Assert.Contains("__c.Read(global::System.Guid.Parse(__uid), ctx)", code, StringComparison.Ordinal);
    }


    [Theory(DisplayName = "each scalar type binds with a culture-independent parse")]
    [InlineData("System.Guid? g", "global::System.Guid.TryParse(ctx.Request.Query[\"g\"].ToString(), out var __qv_g) ? __qv_g : (global::System.Guid?)null")]
    [InlineData("bool? b", "global::System.Boolean.TryParse(ctx.Request.Query[\"b\"].ToString(), out var __qv_b) ? __qv_b : (global::System.Boolean?)null")]
    [InlineData("int? n", "global::System.Int32.TryParse(ctx.Request.Query[\"n\"].ToString(), global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var __qv_n) ? __qv_n : (global::System.Int32?)null")]
    [InlineData("long? n", "global::System.Int64.TryParse")]
    [InlineData("double? d", "global::System.Double.TryParse")]
    [InlineData("decimal? d", "global::System.Decimal.TryParse")]
    [InlineData("System.DateTime? at", "global::System.DateTime.TryParse")]
    public void Each_scalar_type_binds_with_a_culture_independent_parse(string parameter, string expected)
    {
        var code = Endpoints("""[Get("things")]""", $"Read([CurrentUser] System.Guid userId, {parameter})");

        Assert.Contains(expected, code, StringComparison.Ordinal);
        Assert.DoesNotContain("CurrentCulture", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "IReadOnlyList<string> binds every occurrence, mapping a null entry to the empty string")]
    public void A_multi_value_parameter_binds_every_occurrence()
    {
        var code = Endpoints("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, System.Collections.Generic.IReadOnlyList<string> tag)");

        Assert.Contains(
            """var tag = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select("""
            + """ctx.Request.Query["tag"], static __qs => __qs ?? ""));""",
            code, StringComparison.Ordinal);
        Assert.DoesNotContain("__qv_tag", code, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a NON-nullable query parameter is enforced with a 400, so required:true is not a claim without a check")]
    public void A_non_nullable_query_parameter_is_enforced()
    {
        var code = Endpoints("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, System.Guid tenant)");

        Assert.Contains("var __q_tenant = global::System.Guid.TryParse", code, StringComparison.Ordinal);
        Assert.Contains("if (__q_tenant is null)", code, StringComparison.Ordinal);
        Assert.Contains("query parameter 'tenant' is required and must be a valid guid", code, StringComparison.Ordinal);
        Assert.Contains("var tenant = __q_tenant.Value;", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a nullable query parameter is NOT enforced — absent or unparseable is null")]
    public void A_nullable_query_parameter_is_not_enforced()
    {
        var code = Endpoints("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, System.Guid? tenant)");

        Assert.DoesNotContain("is required", code, StringComparison.Ordinal);
        Assert.Contains("var tenant = global::System.Guid.TryParse", code, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "the OpenAPI document carries in:query entries beside the in:path ones")]
    public void The_openapi_document_carries_query_parameters()
    {
        var doc = OpenApi("""[Get("things/{id}")]""",
            "Read([CurrentUser] System.Guid userId, System.Guid id, string? q, int? limit, System.Guid tenant)");

        Assert.Contains("""{\"name\":\"id\",\"in\":\"path\",\"required\":true,\"schema\":{\"type\":\"string\"}}""", doc, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"q\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"string\"}}""", doc, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"limit\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"integer\"}}""", doc, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"tenant\",\"in\":\"query\",\"required\":true,\"schema\":{\"type\":\"string\"}}""", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a multi-value query parameter is documented as an array of strings")]
    public void A_multi_value_query_parameter_is_documented_as_an_array()
    {
        var doc = OpenApi("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, System.Collections.Generic.IReadOnlyList<string> tag)");

        Assert.Contains("""{\"name\":\"tag\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a query parameter does not become a requestBody, and a body DTO still does")]
    public void A_query_parameter_is_not_mistaken_for_a_request_body()
    {
        var queryOnly = OpenApi("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, string? q)");
        Assert.DoesNotContain("requestBody", queryOnly, StringComparison.Ordinal);

        var withBody = OpenApi("""[Post("things")]""",
            "Create([CurrentUser] System.Guid userId, string? q, QueryBindingProbe.Payload dto)");
        Assert.Contains("requestBody", withBody, StringComparison.Ordinal);
        Assert.Contains("""#/components/schemas/Payload""", withBody, StringComparison.Ordinal);
        Assert.Contains("""{\"name\":\"q\",\"in\":\"query\",\"required\":false,\"schema\":{\"type\":\"string\"}}""", withBody, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an action with neither a route token nor a query parameter emits no parameters array")]
    public void An_action_with_no_parameters_emits_no_parameters_array()
    {
        var doc = OpenApi("""[Get("things")]""", "Read([CurrentUser] System.Guid userId)");

        Assert.DoesNotContain("parameters", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "every emitted query expression is legal C# — the generated endpoint compiles")]
    public void Every_emitted_query_expression_compiles()
    {
        var source = Probe("""[Get("things/{id}")]""", """
            Read([CurrentUser] System.Guid userId, System.Guid id, HttpContext http,
                 string? s, string sReq,
                 System.Guid? g, System.Guid gReq,
                 bool? b, bool bReq,
                 int? i, int iReq,
                 long? l, long lReq,
                 double? d, double dReq,
                 float? f, float fReq,
                 decimal? m, decimal mReq,
                 System.DateTime? at, System.DateTime atReq,
                 System.DateOnly? on, System.DateOnly onReq,
                 System.Collections.Generic.IReadOnlyList<string> tag)
            """);

        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out _);

        var generated = output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal));

        var errors = output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == generated)
            .Select(d => d.Id + " " + d.GetMessage() + " @ " + d.Location.GetLineSpan().StartLinePosition)
            .ToArray();

        Assert.Empty(errors);
    }


    [Fact(DisplayName = "a validation attribute on an action PARAMETER is a build error, not a silent no-op")]
    public void A_minivalidation_attribute_on_a_parameter_is_a_build_error()
    {
        var diagnostics = Diagnose(Probe("""[Get("things")]""",
            "Read([CurrentUser] System.Guid userId, [Neemle.ApiLite.Validation.MaxLength(5)] string? q)"));

        var reported = diagnostics.Single(d => d.Id == "APILITE006");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("ValidationGenerator only ever iterates", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the same attribute on a DTO PROPERTY stays legal — it is read there")]
    public void The_same_attribute_on_a_property_stays_legal()
    {
        var diagnostics = Diagnose(Probe("""[Post("things")]""",
            "Create([CurrentUser] System.Guid userId, QueryBindingProbe.Payload dto)"));

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE006");
    }


    private const string Payload = """
        namespace QueryBindingProbe
        {
            public sealed class Payload
            {
                [Neemle.ApiLite.Validation.Required] public string? Name { get; set; }
            }

            public partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext
            {
            }
        }
        """;

    private static string Probe(string actionAttributes, string signature) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace QueryBindingProbe;

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """ + "\n" + Payload;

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

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "QueryBindingProbe",
        [CSharpSyntaxTree.ParseText(source)],
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static readonly MetadataReference[] References = BuildReferences();

    private static MetadataReference[] BuildReferences()
    {
        Type[] required =
        [
            typeof(object),
            typeof(Neemle.ApiLite.ApiControllerAttribute),
            typeof(Neemle.ApiLite.IAuthenticator),
            typeof(Neemle.ApiLite.Validation.RequiredAttribute),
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
