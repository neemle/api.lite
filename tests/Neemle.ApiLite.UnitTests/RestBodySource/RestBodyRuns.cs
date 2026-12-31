using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-271: one fixture built for one error mode and one JSON path. Each of its actions is served by the generated
// REST endpoint and also by a method made of the body builder's statements, whose body is a byte[] that no request
// holds and whose sink hands the refusal back.
internal sealed class RestBodyRuns
{
    private const string Fixture = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Fx;

        public enum Tone { Low, High }

        public sealed class Line { public required string Sku { get; set; } }

        public sealed class Item
        {
            [Required, MaxLength(3)] public string? Name { get; set; }
            public required int Count { get; set; }
            [Check(nameof(Even))] public int Step { get; set; }
            public Tone Tone { get; set; }
            public List<Line> Lines { get; set; } = new();
            [McpConfiguredMap] public Dictionary<string, object?>? Bag { get; set; }
            public static bool Even(int value) => value % 2 == 0;
        }

        public sealed class Bare
        {
            public required string Title { get; set; }
            public string Note { get; set; } = "";
            public List<Line> Lines { get; set; } = new();
        }

        public sealed class Plain { public string? Text { get; set; } }

        public struct Point { public int X { get; set; } }

        public static class Show
        {
            public static Task<IResult> As(object? value) =>
                Task.FromResult(Results.Text(JsonSerializer.Serialize(value), "text/plain"));
        }

        [ApiController]
        public sealed class Bodies
        {
            [Post("item")] public Task<IResult> Make(Item body) => Show.As(body);
            [Post("bare")] public Task<IResult> Keep(Bare body) => Show.As(body);
            [Post("plain")] public Task<IResult> Free(Plain body) => Show.As(body);
            [Post("point")] public Task<IResult> Spot(Point body) => Show.As(body);
            [Post("maybe")] public Task<IResult> Maybe(Point? body) => Show.As(body);
        }
        """;

    // What System.Text.Json's generator would write; no generator but the library's runs over a fixture.
    private const string Context = """
        #nullable enable
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;

        namespace Fx;

        [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
        public sealed class Ctx : JsonSerializerContext
        {
            private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            };

            public Ctx() : base(null) { }
            public static Ctx Default { get; } = new();
            protected override JsonSerializerOptions? GeneratedSerializerOptions => Web;
            public override JsonTypeInfo? GetTypeInfo(Type type) => Web.GetTypeInfo(type);
            public JsonTypeInfo<Item> Item => Of<Item>();
            public JsonTypeInfo<Bare> Bare => Of<Bare>();
            public JsonTypeInfo<Plain> Plain => Of<Plain>();
            public JsonTypeInfo<Point> Point => Of<Point>();
            public JsonTypeInfo<Point?> NullablePoint => Of<Point?>();
            private static JsonTypeInfo<T> Of<T>() => (JsonTypeInfo<T>)Web.GetTypeInfo(typeof(T));
        }
        """;

    private static readonly ConcurrentDictionary<(bool List, bool Stj), Lazy<RestBodyRuns>> Built = new();

    private readonly Assembly assembly;
    private readonly List<RouteEndpoint> endpoints;
    private readonly ApiGenerator.Controller controller;

    private RestBodyRuns(bool list, bool stj)
    {
        var properties = Properties(list, stj);
        var run = Generated(properties, stj);
        var bindings = ApiLiteBindings.From(properties.GlobalOptions);
        var symbol = run.Output.GetTypeByMetadataName("Fx.Bodies")!;
        var wire = OpenApiWireSettings.From(properties.GlobalOptions).In(run.Output);
        controller = ApiGenerator.ReadController(symbol, ModelDeclarations.Empty, wire, list);
        var json = bindings.UsesJsonLite ? null : ApiGenerator.FindJsonContext(run.Output);
        var methods = controller.Actions.Select(action => Method(action, json, bindings));
        assembly = GeneratedFixture.Load(run with
        {
            Output = run.Output.AddSyntaxTrees(methods.Select(m => GeneratorCompileHarness.Parse(m))),
        });
        endpoints = EndpointRuntimeHarness.Endpoints(
            assembly, EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider());
    }

    internal static RestBodyRuns For(bool list, bool stj) =>
        Built.GetOrAdd((list, stj), key => new(() => new RestBodyRuns(key.List, key.Stj))).Value;

    // The builder over values that are not from a request: a refusal is returned, not written.
    private static BodyBinding.Source OverBytes => new(
        Cs.Id("sent"), Request: false,
        new BodyBinding.Sink(
            text => [Cs.Return(Cs.Literal("error:" + text))],
            message => [Cs.Return(Cs.Binary(CsOperator.Add, Cs.Literal("error:"), message))],
            answer => [Cs.Return(Cs.Binary(CsOperator.Add, Cs.Literal("answer:"), answer))],
            sink => [Cs.Return(sink)]));

    private static BuildProperties Properties(bool list, bool stj)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteValidationErrors"] = list ? "list" : "first",
        };
        if (stj) values["build_property.ApiLiteJson"] = "stj";
        return new BuildProperties(values);
    }

    private static GeneratorCompileHarness.Outcome Generated(BuildProperties properties, bool stj)
    {
        var trees = new List<SyntaxTree> { GeneratorCompileHarness.Parse(Fixture) };
        if (stj) trees.Add(GeneratorCompileHarness.Parse(Context));
        var compilation = GeneratorCompileHarness.Compile(
            "RestBodies_" + Guid.NewGuid().ToString("N"), trees, GeneratedFixture.HostReferences());
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run;
    }

    private static string Method(ApiGenerator.Action action, string? json, ApiLiteBindings bindings)
    {
        var body = action.Params.Single();
        var statements = ApiGenerator.BodyStatements(body, json, bindings, OverBytes).ToList();
        var controller = new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
        {
            Type = EndpointEmit.GlobalType("Fx.Bodies"),
        };
        statements.Add(Cs.Return(controller.Member(action.Name).Call(Cs.Id(body.Name)).Await()));

        return Cs.Document().Class("Built_" + action.Name).Public().Static()
            .Method(Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type("object")), "Run")
            .Public().Static().Async()
            .Parameter(EndpointEmit.GlobalType("byte[]"), "sent")
            .Body(statements.ToArray()).End().End().Render();
    }

    // What REST answers a request holding these bytes.
    internal async Task<string> OverRest(string action, byte[] body)
    {
        var route = controller.Actions.Single(a => a.Name == action).Route;
        var endpoint = endpoints.Single(e => e.RoutePattern.RawText == route);
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var captured = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = "POST";
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new MemoryStream(body);
            });
        if (captured.StatusCode == 200) return "ok:" + captured.Text;
        Assert.Equal(400, captured.StatusCode);
        return Refused(captured.Text);
    }

    // What the builder's statements answer the same bytes with, written the same way.
    internal async Task<string> OverBytesOnly(string action, byte[] body)
    {
        var run = assembly.GetType("Built_" + action)!.GetMethod("Run")!;
        var answer = await (Task<object>)run.Invoke(null, [body])!;
        if (answer is ValidationErrorSink sink) return Entries(sink.Errors, sink.Truncated);
        if (answer is string text) return text.StartsWith("answer:", StringComparison.Ordinal) ? Single(text) : text;
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        return "ok:" + (await EndpointRuntimeHarness.CaptureAsync((IResult)answer, services)).Text;
    }

    // Over bytes only the configured-map check, which the application binds, hands a ready answer; it holds one text.
    private static string Single(string answer)
    {
        using var document = JsonDocument.Parse(answer["answer:".Length..]);
        var member = Assert.Single(document.RootElement.EnumerateObject());
        Assert.Equal("error", member.Name);
        var text = member.Value.GetString()!;
        Assert.Contains("bag.", text, StringComparison.Ordinal);
        return "error:" + text;
    }

    private static string Refused(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("errors", out var errors)) return "error:" + root.GetProperty("error").GetString();
        var read = errors.EnumerateArray().Select(e => new ValidationError(
            e.GetProperty("field").GetString()!, e.GetProperty("code").GetString()!,
            e.GetProperty("message").GetString()!));
        return Entries(read, root.TryGetProperty("truncated", out var cut) && cut.GetBoolean());
    }

    private static string Entries(IEnumerable<ValidationError> errors, bool truncated) =>
        "entries:" + string.Join(";", errors.Select(e => e.Field + "|" + e.Code + "|" + e.Message))
        + (truncated ? ";truncated" : "");

    internal static byte[] Utf8(string body) => Encoding.UTF8.GetBytes(body);
}
