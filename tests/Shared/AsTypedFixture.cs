using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115: one application whose methods are endpoints and, where MCP can bind the parameter, tools of the same
// method, so a test sends one value to both and reads what the action was handed.
internal static class AsTypedFixture
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Typed
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Body(
                [property: OneOf("red", "green")] string? Color = null,
                [property: Maximum(1.1)] float? Top = null,
                [property: Minimum(0.7)] float? Bottom = null,
                [property: Maximum(16777217)] float? Big = null,
                [property: Minimum(9.070368868759527)] decimal? Least = null,
                [property: Maximum(9.070368868759527)] decimal? Most = null,
                [property: Pattern("^a+$")] string? Code = null);

            public sealed record Tag(
                [property: OneOf("red", "green")] string? Color = null,
                [property: Pattern("^a+$")] string? Code = null,
                [property: Maximum(1.1)] double? Top = null);

            [ApiController("typed")]
            public sealed class TypedController
            {
                private static Task<Outcome<Done>> Saw(string seen) =>
                    Task.FromResult(Outcome<Done>.Ok(new Done("ran:" + seen)));

                private static Task<Outcome<Done>> All(IReadOnlyList<string>? values) =>
                    Saw(string.Join("|", values ?? Array.Empty<string>()));

                private static Task<Outcome<Done>> Got(params IFormattable?[] values) => Saw(string.Concat(
                    Array.ConvertAll(values, value => value is null
                        ? "" : " " + value.ToString(null, System.Globalization.CultureInfo.InvariantCulture))));

                [Post("body")]
                public Task<Outcome<Done>> Keep(Body body) => Saw(body.Color + "|" + body.Code + string.Concat(
                    Array.ConvertAll(
                        new IFormattable?[] { body.Top, body.Bottom, body.Big, body.Least, body.Most },
                        value => value is null
                            ? "" : " " + value.ToString(null, System.Globalization.CultureInfo.InvariantCulture))));

                [Post("tag")]
                [McpTool("t.tag", Description = "tag", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Label(Tag body) => Saw(body.Color + "|" + body.Code);

                [Get("set")]
                [McpTool("t.set", Description = "set", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Set(
                    [ApiParam("m", Values = new[] { "open", "closed" })] string? mode) => Saw(mode ?? "-");

                [Get("route/{mode}")]
                public Task<Outcome<Done>> Route(
                    [ApiParam("m", Values = new[] { "open", "closed" })] string mode) => Saw(mode);

                [Get("free")]
                [McpTool("t.free", Description = "free", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Free(IReadOnlyList<string>? tag) => All(tag);

                [Get("one")]
                [McpTool("t.one", Description = "one", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> One(
                    [ApiParam("t", Values = new[] { "a", "b" }, Single = true)] IReadOnlyList<string>? tag) => All(tag);

                [Get("only")]
                [McpTool("t.only", Description = "only", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Only([ApiParam("", Single = true)] IReadOnlyList<string>? tag) => All(tag);

                [Get("lengths")]
                [McpTool("t.lengths", Description = "lengths", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Lengths(
                    [ApiParam("t", MinLength = 1, MaxLength = 3)] IReadOnlyList<string>? tag) => All(tag);

                [Get("text")]
                [McpTool("t.text", Description = "text", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Text([ApiParam("x", MinLength = 2, MaxLength = 3)] string value) =>
                    Saw(value);

                [Get("id")]
                [McpTool("t.id", Description = "id", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Identify([ApiParam("u", Format = "uuid")] string? id) => Saw(id ?? "-");

                [Get("day")]
                [McpTool("t.day", Description = "day", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Day([ApiParam("d", Format = "date")] string? day) => Saw(day ?? "-");

                [Get("stamp")]
                [McpTool("t.stamp", Description = "stamp", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Stamp([ApiParam("d", Format = "date-time")] string? at) => Saw(at ?? "-");

                [Get("count")]
                [McpTool("t.count", Description = "count", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Count([ApiParam("c", Minimum = 2, Maximum = 4)] int count) =>
                    Saw(count.ToString());

                [Get("ratio")]
                [McpTool("t.ratio", Description = "ratio", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Ratio([ApiParam("r", Minimum = 1.1, Maximum = 1.1)] double? ratio) =>
                    Got(ratio);

                [Get("alias")]
                [McpTool("t.alias", Description = "alias", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["kind = kind | sort"])]
                public Task<Outcome<Done>> Alias([ApiParam("k", Values = new[] { "a" })] string kind) => Saw(kind);

                [Authorize]
                [Get("gated")]
                [McpTool("t.gated", Description = "gated", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Gated([ApiParam("g", Values = new[] { "a" })] string mode) => Saw(mode);

                [Get("single")]
                public Task<Outcome<Done>> Narrow([ApiParam("f", Minimum = 1.1, Maximum = 1.1)] float? f) =>
                    Got(f);

                [Get("exact")]
                public Task<Outcome<Done>> Exact(
                    [ApiParam("m", Minimum = 9.070368868759527, Maximum = 9.070368868759527)] decimal? m) => Got(m);

                [Get("wide")]
                public Task<Outcome<Done>> Wide(
                    [ApiParam("w", Maximum = 1e39)] float? w, [ApiParam("n", Minimum = 1e-30)] decimal? n) =>
                    Got(w, n);

                [Get("scalars")]
                [McpTool("t.scalars", Description = "scalars", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Scalars(Guid? gid, bool? flag, int? n, double? d) =>
                    Got(gid, flag is null ? null : (int?)Convert.ToInt32(flag.Value), n, d);

                [Get("more")]
                public Task<Outcome<Done>> More(long? big, decimal? money, float? f, Guid owner) =>
                    Got(big, money, f, owner);

                [Get("key/{mode}")]
                public Task<Outcome<Done>> Key(Guid mode) => Got(mode);

                [Get("num/{mode}")]
                public Task<Outcome<Done>> Num(int mode) => Got(mode);

                [Get("at/{mode}")]
                [McpTool("t.at", Description = "at", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> At([ApiParam("a", Values = new[] { "a" })] string mode) => Saw(mode);

                [Authorize]
                [RequirePermission("typed.read")]
                [Get("permitted")]
                [McpTool("t.permitted", Description = "permitted", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Permitted([ApiParam("p", Values = new[] { "a" })] string mode) =>
                    Saw(mode);

                [Get("on")]
                public Task<Outcome<Done>> On(DateOnly? on) => Saw(on?.ToString("yyyy-MM-dd") ?? "-");

                [Get("when")]
                [McpTool("t.when", Description = "when", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> When(DateTime? at) => Saw(at?.ToString("yyyy-MM-dd") ?? "-");
            }

            [McpToolHost]
            public partial class TypedMcp : McpHost;
        }
        """;

    internal static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");

    internal static readonly Lazy<Assembly> Built = new(() => Load(
        "AsTyped", Source, new ApiGenerator(), new ValidationGenerator(), new McpToolGenerator(),
        new JsonCodecGenerator()));

    // The source compiled by the generators, its bodies read by the emitted JSON codecs, loaded and registered.
    internal static Assembly Load(string name, string source, params IIncrementalGenerator[] generators) =>
        Load(name, source, [], generators);

    internal static Assembly Load(
        string name, string source, (string Key, string Value)[] further,
        params IIncrementalGenerator[] generators)
    {
        var properties = further.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        properties["build_property.ApiLiteJson"] = "jsonlite";
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(properties), generators);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    // The refusal text of an answer, or the text the action answered with (which starts "ran:").
    internal static async Task<(int Status, string Text)> Rest(
        string path, string query = "", string? body = null, string? mode = null)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(Caller.ToString()).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.Endpoints(Built.Value, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/typed/" + path);
        var route = new Dictionary<string, string>();
        if (mode is not null) route["mode"] = mode;
        var answer = await EndpointRuntimeHarness.InvokeAsync(endpoint, services, route, context =>
        {
            context.Request.QueryString = new QueryString(query);
            if (body is null) return;
            context.Request.Method = "POST";
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
        using var document = JsonDocument.Parse(answer.Text);
        var root = document.RootElement;
        var text = root.TryGetProperty("error", out var error) ? error : root.GetProperty("seen");
        return (answer.StatusCode, text.GetString()!);
    }

    internal static Task<(bool Refused, string Text)> Tool(
        string tool, string arguments, IAdmissionStage? admission = null, Guid? user = null) =>
        Call(Built.Value, "Typed.TypedMcp", tool, arguments, admission, user);

    // A tool of a generated host, called through its dispatcher.
    internal static async Task<(bool Refused, string Text)> Call(
        Assembly assembly, string hostName, string tool, string arguments, IAdmissionStage? admission = null,
        Guid? user = null)
    {
        var collection = EndpointRuntimeHarness.BaseServices(null);
        if (admission is not null) collection.AddSingleton(admission);
        await using var services = collection.BuildServiceProvider();
        var host = Activator.CreateInstance(assembly.GetType(hostName)!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var userId = user ?? Caller;
        var answer = await (Task<string>)dispatch.Invoke(
            host, [tool, services, new McpCaller(userId.ToString()), "1", userId, parsed.RootElement])!;
        using var document = JsonDocument.Parse(answer);
        var result = document.RootElement.GetProperty("result");
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    internal static async Task Refuses(Task<(int Status, string Text)> answer, string message) =>
        Assert.Equal((400, message), await answer);

    internal static async Task Refuses(Task<(bool Refused, string Text)> answer, string message) =>
        Assert.Equal((true, message), await answer);
}
