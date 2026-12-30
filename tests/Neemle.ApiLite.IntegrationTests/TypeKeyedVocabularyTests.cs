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

public sealed class TypeKeyedVocabularyTests
{

    [Fact(DisplayName = "the vocabulary key is a TYPE, which is what lets it be driven by the enum")]
    public void The_vocabulary_key_is_a_type()
    {
        var declared = typeof(Neemle.ApiLite.ApiParamAttribute).GetProperty("ValuesFrom");

        Assert.NotNull(declared);

        Assert.Equal(typeof(Type), declared!.PropertyType);
        Assert.NotNull(declared.GetSetMethod());
    }

    [Fact(DisplayName = "the enum is the ONLY place the members are written — adding one changes the document and nothing else")]
    public void Adding_a_member_to_the_enum_is_the_whole_change()
    {
        const string declaration =
            """Read([ApiParam(ValuesFrom = typeof(Phase))] string? phase)""";

        var two = OpenApi(declaration, "public enum Phase { open, closed }");
        var three = OpenApi(declaration, "public enum Phase { open, closed, archived }");

        Assert.Contains("""\"enum\":[\"open\",\"closed\"]""", two, StringComparison.Ordinal);
        Assert.Contains("""\"enum\":[\"open\",\"closed\",\"archived\"]""", three, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the members are published in the order Enum.GetNames returns, not alphabetically")]
    public void The_members_are_published_in_declaration_order()
    {
        var doc = OpenApi(
            """Read([ApiParam(ValuesFrom = typeof(Rank))] string? rank)""",
            "public enum Rank { zulu, alpha, mike }");

        Assert.Contains("""\"enum\":[\"zulu\",\"alpha\",\"mike\"]""", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an explicitly-valued enum publishes the order the REFUSAL message uses, not the source order")]
    public void An_explicitly_valued_enum_publishes_the_runtime_order()
    {
        var doc = OpenApi(
            """Read([ApiParam(ValuesFrom = typeof(Rank))] string? rank)""",
            "public enum Rank { zulu = 20, alpha = 0, mike = 10 }");

        Assert.Equal(["alpha", "mike", "zulu"], Enum.GetNames(typeof(RuntimeRank)));
        Assert.Contains("""\"enum\":[\"alpha\",\"mike\",\"zulu\"]""", doc, StringComparison.Ordinal);
    }

    private enum RuntimeRank { zulu = 20, alpha = 0, mike = 10 }

    [Fact(DisplayName = "an enum with two names for one value is APILITE012 — one of them round-trips to the other")]
    public void An_aliased_enum_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which rank", ValuesFrom = typeof(Rank))] string? rank)""",
                "public enum Rank { medium = 1, normal = 1, high = 2 }")),
            d => d.Id == "APILITE012");

        Assert.Contains("share one underlying value", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ValuesFrom naming a type with no members to read is APILITE012, naming it")]
    public void A_type_with_no_members_to_read_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which phase", ValuesFrom = typeof(Phase[]))] string? phase)""",
                "public enum Phase { open, closed }")),
            d => d.Id == "APILITE012");

        Assert.Contains("is not an enum", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Phase[]", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a description carrying a control character survives both escaping layers")]
    public void A_control_character_survives_both_escaping_layers()
    {
        var doc = OpenApi("""Read([ApiParam("line one\nline two")] string? q)""");

        Assert.Contains(@"line one\\u000aline two", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("line one\nline two", doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a repeated parameter's vocabulary lands on ITEMS, because it describes one occurrence")]
    public void A_repeated_parameters_vocabulary_lands_on_items()
    {
        var doc = OpenApi(
            """Read([ApiParam(ValuesFrom = typeof(Phase))] System.Collections.Generic.IReadOnlyList<string> phase)""",
            "public enum Phase { open, closed }");

        Assert.Contains(
            """\"schema\":{\"type\":\"array\",\"items\":{\"type\":\"string\",\"enum\":[\"open\",\"closed\"]}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a type-keyed vocabulary needs no prose, which is what keeps the MCP hint its single home")]
    public void A_type_keyed_vocabulary_needs_no_description()
    {
        var diagnostics = Diagnose(Probe(
            """[Get("things")]""",
            """Read([ApiParam(ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }"));

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "a hand-written Values list without prose is STILL a build error — the exemption is the type, not vocabularies")]
    public void A_hand_written_list_without_prose_is_still_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam(Values = new[] { "open", "closed" })] string? phase)""")),
            d => d.Id == "APILITE012");

        Assert.Contains("constrains what VALUES are accepted", reported.GetMessage(), StringComparison.Ordinal);
    }



    [Fact(DisplayName = "ValuesFrom naming a type that is not an enum is APILITE012, naming the type")]
    public void A_non_enum_vocabulary_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which phase", ValuesFrom = typeof(TypeKeyedProbe.NotAnEnum))] string? phase)""",
                "public sealed class NotAnEnum { }")),
            d => d.Id == "APILITE012");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("is not an enum", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("NotAnEnum", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ValuesFrom naming an enum with no members is APILITE012, not an empty enumeration")]
    public void An_empty_enum_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which phase", ValuesFrom = typeof(Empty))] string? phase)""",
                "public enum Empty { }")),
            d => d.Id == "APILITE012");

        Assert.Contains("no members", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ValuesFrom naming a [Flags] enum is APILITE012 — the members are not the accepted values")]
    public void A_flags_enum_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which flags", ValuesFrom = typeof(Access))] string? access)""",
                "[System.Flags] public enum Access { read = 1, write = 2 }")),
            d => d.Id == "APILITE012");

        Assert.Contains("[Flags]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("COMBINATIONS", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ValuesFrom written naming no type at all is APILITE012, not a key that evaporates")]
    public void A_vocabulary_naming_no_type_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which phase", ValuesFrom = null)] string? phase)""")),
            d => d.Id == "APILITE012");

        Assert.Contains("without naming a type", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a route token carries a type-keyed vocabulary too, into the path parameter's schema")]
    public void A_route_token_publishes_its_vocabulary()
    {
        var doc = Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", Probe(
            """[Get("things/{phase}")]""",
            """Read([ApiParam(ValuesFrom = typeof(Phase))] string phase)""",
            "public enum Phase { open, closed }"));

        Assert.Contains(
            """{\"name\":\"phase\",\"in\":\"path\",\"required\":true,\"schema\":{\"type\":\"string\",\"enum\":[\"open\",\"closed\"]}}""",
            doc, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "declaring Values and ValuesFrom together is APILITE012 — two vocabularies is a question with no answer")]
    public void Two_vocabularies_on_one_parameter_is_a_build_error()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""",
                """Read([ApiParam("which phase", Values = new[] { "open" }, ValuesFrom = typeof(Phase))] string? phase)""",
                "public enum Phase { open, closed }")),
            d => d.Id == "APILITE012");

        Assert.Contains("two vocabularies", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ValuesFrom on a parameter that does not bind as text is APILITE012")]
    [InlineData("""Read([ApiParam("how many", ValuesFrom = typeof(Phase))] int? size)""")]
    [InlineData("""Read([ApiParam("an id", ValuesFrom = typeof(Phase))] System.Guid? id)""")]
    public void A_vocabulary_on_a_non_text_parameter_is_a_build_error(string signature)
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Get("things")]""", signature, "public enum Phase { open, closed }")),
            d => d.Id == "APILITE012");

        Assert.Contains("does not bind as text", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ValuesFrom where no generator reads it at all is still APILITE011")]
    public void A_vocabulary_no_generator_reads_is_still_inert()
    {
        var reported = Assert.Single(
            Diagnose(Probe("""[Post("things")]""",
                """Create([ApiParam("the body", ValuesFrom = typeof(Phase))] TypeKeyedProbe.Payload dto)""",
                "public enum Phase { open, closed }\npublic sealed class Payload { public string? Name { get; set; } }")),
            d => d.Id == "APILITE011");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("REQUEST BODY", reported.GetMessage(), StringComparison.Ordinal);
    }



    [Fact(DisplayName = "a type-keyed vocabulary emits no binding-site check at all")]
    public void A_type_keyed_vocabulary_emits_no_check()
    {
        var code = Endpoints(
            """Read([ApiParam(ValuesFrom = typeof(Phase))] System.Collections.Generic.IReadOnlyList<string> phase)""",
            "public enum Phase { open, closed }");

        Assert.DoesNotContain("ApiParamChecks", code, StringComparison.Ordinal);
        Assert.DoesNotContain("__cv_phase", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a hand-written Values list DOES emit one, so the difference is deliberate rather than a hole")]
    public void A_hand_written_list_still_emits_a_check()
    {
        var code = Endpoints(
            """Read([ApiParam("which phase", Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)""");

        Assert.Contains("ApiParamChecks.InSet", code, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the generated endpoint passes every value through, leaving the refusal to the action's reader")]
    [InlineData("?phase=open")]
    [InlineData("?phase=nope")]
    [InlineData("?phase=")]
    public async Task The_generated_endpoint_refuses_nothing(string query)
    {
        var run = await Invoke(
            """Read([ApiParam(ValuesFrom = typeof(Phase))] string? phase)""",
            "public enum Phase { open, closed }",
            query);

        Assert.Equal(200, run.Status);
    }

    private sealed record Response(int Status, string Body);

    private static async Task<Response> Invoke(string signature, string extra, string query)
    {
        var assembly = EmitProbe(Probe("""[Get("things")]""", signature, extra));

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

        var name = "TypeKeyedProbe" + System.Threading.Interlocked.Increment(ref _probeSequence);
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

    private static string Probe(string actionAttributes, string signature, string extra = "") => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace TypeKeyedProbe;

        {{extra}}

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private static string Endpoints(string signature, string extra = "") =>
        Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", Probe("""[Get("things")]""", signature, extra));

    private static string OpenApi(string signature, string extra = "") =>
        Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", Probe("""[Get("things")]""", signature, extra));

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
            "TypeKeyedProbe",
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
