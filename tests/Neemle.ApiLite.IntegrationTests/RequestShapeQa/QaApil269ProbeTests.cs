using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-269 QA proof (throwaway, never merged): RequestShape beside what the generated REST endpoint really reads.
[Trait("Layer", "Integration")]
public sealed class QaApil269ProbeTests(ITestOutputHelper output)
{
    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string Tenant = "22222222-2222-2222-2222-222222222222";
    private const string Invalid = "400 {\"error\":\"invalid JSON body\"}";

    private const string Head = "#nullable enable\n" + ModelRestHosts.Usings + ModelRestHosts.LeaseVibe
        + ModelRestHosts.LeaseVibeTypes;

    private const string Main = Head + """
        public sealed record Line(string Label);
        public sealed record Draft(
            string Title, [property: System.Text.Json.Serialization.JsonPropertyName("renamed_to")] string Was);

        [ApiController]
        public sealed class ProbeController
        {
            private static Task<IResult> Said(string text) => Task.FromResult(Results.Text(text, "text/plain"));

            [Authorize] [Get("t/{tenantId}/ping")]
            public Task<IResult> Ping(HttpContext ctx) => Said("ran:" + LvFacts.Of(ctx).TenantId);
            [Authorize] [Delete("t/{tenantId}/cache")] public Task<IResult> Clear() => Said("cleared");
            [Authorize] [Post("t/{tenantId}/notes")] public Task<IResult> Note(Line line) => Said("note:" + line.Label);
            [Post("nullable")] public Task<IResult> MaybeNull(Line? line) => Said(line?.Label ?? "null");
            [Post("save/{id}")] public Task<IResult> Save(Guid id, Draft draft, string? search, int page) =>
                Said(id + "|" + draft.Title + "|" + draft.Was + "|" + search + "|" + page);
        }
        """;

    private const string Wrapper = Head + """
        public sealed record Line(string Label);

        [ApiController]
        public sealed class ProbeController
        {
            [Post("optional")] public Task<IResult> Wrapped(Optional<Line> line) => Task.FromResult(
                Results.Text(line.IsPresent + ":" + (line.Value?.Label ?? "null"), "text/plain"));
        }
        """;

    private static readonly Lazy<Assembly> MainRest = new(() => RestJsonLite.Build("QaApil269Main", Main));

    [Fact]
    public async Task A_model_token_no_parameter_takes_is_read_by_rest()
    {
        await Expect(Main, "Ping", "t/{tenantId}/ping", Tenant, null, "fields=[] reasons=0", "200 ran:" + Tenant);
        await Expect(Main, "Ping", "t/{tenantId}/ping", "x", null, "fields=[] reasons=0",
            "400 {\"error\":\"route parameter 'tenantId' must be a valid guid\"}");
        await Expect(Main, "Clear", "t/{tenantId}/cache", Tenant, null, "fields=[] reasons=0", "200 cleared");
        await Expect(Main, "Note", "t/{tenantId}/notes", Tenant, "{\"label\":\"a\"}",
            "fields=[label Body label] reasons=0", "200 note:a");
    }

    private static string Two(string signature) => Head + """
        public sealed record Line(string Label);
        public sealed record Draft(string Title);

        [ApiController]
        public sealed class ProbeController
        {
            [Post("two")] public Task<IResult> Both(
        """ + signature + ") => Task.FromResult(Results.Text(\"ran\", \"text/plain\"));\n}\n";

    [Theory]
    [InlineData("Line first, Draft second", "fields=[label Body label; title Body title] reasons=0")]
    [InlineData("List<string> tags, List<string> others", "fields=[tags Body *; others Body *] reasons=0")]
    public void Two_checked_body_parameters_do_not_compile_on_rest(string signature, string shape)
    {
        var error = Assert.ThrowsAny<Exception>(() => RestJsonLite.Build("QaApil269TwoChecked", Two(signature)));
        var spelt = Spelt(Shape(Two(signature), "Both"));
        output.WriteLine(signature + " | shape " + spelt + " | REST build error CS0128: "
            + error.Message.Contains("CS0128"));
        Assert.Contains("CS0128", error.Message);
        Assert.Equal(shape, spelt);
    }

    [Theory]
    [InlineData("List<int> first, List<long> second", "[1]", "fields=[first Body *; second Body *] reasons=0")]
    [InlineData("uint first, uint second", "1", "fields=[first Body *; second Body *] reasons=0")]
    [InlineData("Line line, List<int> numbers", "{\"label\":\"a\"}", "fields=[label Body label; numbers Body *] reasons=0")]
    public async Task Two_body_parameters_that_compile_are_refused_by_rest(string signature, string json, string shape)
    {
        var rest = RestJsonLite.Build("QaApil269Two", Two(signature));
        var answer = await Send(rest, "two", null, null, json, "");
        var spelt = Spelt(Shape(Two(signature), "Both"));
        output.WriteLine(signature + " body=<" + json + "> shape " + spelt + " | REST " + answer);
        Assert.Equal(Invalid, answer);
        Assert.Equal(shape, spelt);
    }

    [Fact]
    public async Task A_nullable_object_body_on_rest()
    {
        const string one = "fields=[line Body *] reasons=0";
        await Expect(Main, "MaybeNull", "nullable", null, "null", one, "400 {\"error\":\"request body required\"}");
        await Expect(Main, "MaybeNull", "nullable", null, "{\"label\":\"a\"}", one, "200 a");
    }

    [Fact]
    public async Task An_optional_body_on_rest()
    {
        var rest = RestJsonLite.Build("QaApil269Wrapper", Wrapper);
        var shape = Spelt(Shape(Wrapper, "Wrapped"));
        foreach (var (json, expected) in new[]
        {
            ("null", "200 True:null"), ("{\"label\":\"a\"}", "200 True:a"), ("", Invalid),
        })
        {
            var answer = await Send(rest, "optional", null, null, json, "");
            output.WriteLine("Wrapped body=<" + json + "> shape " + shape + " | REST " + answer);
            Assert.Equal("fields=[line Body *] reasons=0", shape);
            Assert.Equal(expected, answer);
        }
    }

    // The request is made of nothing but what the shape says: each field's place and REST name.
    [Fact]
    public async Task Rest_reads_every_field_where_the_shape_puts_it()
    {
        const string id = "33333333-3333-3333-3333-333333333333";
        var sent = new Dictionary<string, string>
        {
            ["id"] = id, ["title"] = "T", ["renamed_to"] = "W", ["search"] = "S", ["page"] = "7",
        };
        var shape = Shape(Main, "Save");
        var route = new Dictionary<string, string>();
        var query = new List<string>();
        var body = new List<string>();
        foreach (var field in shape.Fields)
        {
            var value = sent[field.Name];
            if (field.Place == RequestShape.Place.Route) route[field.RestName!] = value;
            else if (field.Place == RequestShape.Place.Query) query.Add(field.RestName + "=" + value);
            else body.Add("\"" + field.RestName + "\":\"" + value + "\"");
        }

        var answer = await Send(
            MainRest.Value, "save/{id}", null, route, "{" + string.Join(",", body) + "}", "?" + string.Join("&", query));
        output.WriteLine("Save shape " + Spelt(shape) + " | REST " + answer);
        Assert.Equal("200 " + id + "|T|W|S|7", answer);
    }

    private async Task Expect(
        string source, string action, string route, string? tenant, string? json, string shape, string rest)
    {
        var access = Activator.CreateInstance(MainRest.Value.GetType("LvAccess")!)!;
        var values = tenant is null ? null : new Dictionary<string, string> { ["tenantId"] = tenant };
        var answer = await Send(MainRest.Value, route, access, values, json, "");
        var asked = (List<string>)access.GetType().GetProperty("Calls")!.GetValue(access)!;
        var spelt = Spelt(Shape(source, action));
        output.WriteLine(action + " body=<" + json + "> shape " + spelt + " | REST " + answer
            + " | gate " + string.Join(",", asked));
        Assert.Equal(shape, spelt);
        Assert.Equal(rest, answer);
    }

    private static async Task<string> Send(
        Assembly assembly, string route, object? access, Dictionary<string, string>? values, string? json, string query)
    {
        var services = BaseServices(Caller.ToString());
        if (access is not null) services.AddSingleton(access.GetType(), access);
        await using var sp = services.BuildServiceProvider();
        var endpoint = Endpoints(assembly, sp).Single(e => e.RoutePattern.RawText == route);
        var answer = await InvokeAsync(endpoint, sp, values ?? [], ctx =>
        {
            if (query.Length > 0) ctx.Request.QueryString = new QueryString(query);
            if (json is null) return;
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
        return answer.StatusCode + " " + answer.Text;
    }

    private static RequestShape Shape(string source, string action)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "QaApil269Shape", source, GeneratorCompileHarness.PlatformReferences());
        var controller = compilation.GetTypeByMetadataName("ProbeController")!;
        var (method, operation) = OperationReader.Read(controller, ModelDeclarations.Read(compilation))
            .Single(read => read.Method.Name == action);
        var options = new BuildProperties(new Dictionary<string, string>()).GlobalOptions;
        return RequestShape.Of(operation, WireShape.Of(
            method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options)));
    }

    private static string Spelt(RequestShape shape) => "fields=["
        + string.Join("; ", shape.Fields.Select(f => f.Name + " " + f.Place + " " + (f.RestName ?? "*")))
        + "] reasons=" + shape.Reasons.Count;
}
