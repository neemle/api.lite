using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class RestValueHost
{
    private const string Source = """
        using System;
        using System.Globalization;
        using System.Linq;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace RestValues
        {
            public static class Ran
            {
                public static int Times;

                public static Task<IResult> Saw(params object?[] values)
                {
                    Times++;
                    return Task.FromResult(Results.Text(string.Join("|", values.Select(v =>
                        v is null ? "-" : Convert.ToString(v, CultureInfo.InvariantCulture)))));
                }
            }

            [ApiController("v")]
            public class ValuesController
            {
                [Get("d/{v}")] public Task<IResult> D(double v) => Ran.Saw(v);
                [Get("f/{v}")] public Task<IResult> F(float v) => Ran.Saw(v);
                [Get("nd/{v}")] public Task<IResult> Nd(double? v) => Ran.Saw(v);
                [Get("nf/{v}")] public Task<IResult> Nf(float? v) => Ran.Saw(v);
                [Get("ni/{v}")] public Task<IResult> Ni(int? v) => Ran.Saw(v);
                [Get("nl/{v}")] public Task<IResult> Nl(long? v) => Ran.Saw(v);
                [Get("nb/{v}")] public Task<IResult> Nb(bool? v) => Ran.Saw(v);
                [Get("nm/{v}")] public Task<IResult> Nm(decimal? v) => Ran.Saw(v);
                [Get("nt/{v}")] public Task<IResult> Nt(DateTime? v) => Ran.Saw(v?.Year);
                [Get("no/{v}")] public Task<IResult> No(DateOnly? v) => Ran.Saw(v?.Year);
                [Get("ng/{v}")] public Task<IResult> Ng(Guid? v) => Ran.Saw(v);

                [Get("q")]
                public Task<IResult> Q(
                    double? d, float? f, int? i, long? l, bool? b, decimal? m, DateTime? t, DateOnly? o, Guid? g,
                    string? s) =>
                    Ran.Saw(d, f, i, l, b, m, t?.Year, o?.Year, g, s);

                [Get("qr")] public Task<IResult> Qr(double d, float f) => Ran.Saw(d, f);
                [Get("m/{v}")] public Task<IResult> M(decimal v) => Ran.Saw(v);
                [Get("qm")] public Task<IResult> Qm(decimal m) => Ran.Saw(m);
            }
        }
        """;

    private static readonly Lazy<Assembly> Host = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("RestValues", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static int Times => (int)Host.Value.GetType("RestValues.Ran")!.GetField("Times")!.GetValue(null)!;

    internal sealed record Answer(int Status, string Text, bool Ran);

    internal static async Task<Answer> Get(string route, string? value = null, string query = "")
    {
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.Endpoints(Host.Value, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/v/" + route);
        var routeValues = new Dictionary<string, string>();
        if (value is not null) routeValues["v"] = value;
        var before = Times;

        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, routeValues, ctx => ctx.Request.QueryString = new QueryString(query));

        return new Answer(answer.StatusCode, answer.Text, Times != before);
    }

    private static Answer Refusal(string message) => new(400, "{\"error\":\"" + message + "\"}", false);

    internal static async Task RefusesRoute(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    internal static async Task RefusesRequiredQuery(string route, string query, string name, string type) =>
        Assert.Equal(
            Refusal($"query parameter '{name}' is required and must be a valid {type}"),
            await Get(route, query: query));

    internal static async Task RefusesQuery(string query, string name, string type) =>
        Assert.Equal(Refusal($"query parameter '{name}' must be a valid {type}"), await Get("q", query: query));
}
