using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RestUnreadableValueTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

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

    private sealed record Answer(int Status, string Text, bool Ran);

    private static async Task<Answer> Get(string route, string? value = null, string query = "")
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

    [Theory(DisplayName = "[SEC][APIL-207 AC12] a route double or float that is not finite answers 400 naming it, "
                          + "required or nullable, and the action does not run")]
    [InlineData("d/{v}", "NaN", "double")]
    [InlineData("d/{v}", "Infinity", "double")]
    [InlineData("d/{v}", "-Infinity", "double")]
    [InlineData("d/{v}", "1e999", "double")]
    [InlineData("f/{v}", "NaN", "float")]
    [InlineData("f/{v}", "Infinity", "float")]
    [InlineData("f/{v}", "-Infinity", "float")]
    [InlineData("f/{v}", "1e999", "float")]
    [InlineData("f/{v}", "1e39", "float")]
    [InlineData("nd/{v}", "NaN", "double")]
    [InlineData("nd/{v}", "Infinity", "double")]
    [InlineData("nd/{v}", "-Infinity", "double")]
    [InlineData("nd/{v}", "1e999", "double")]
    [InlineData("nf/{v}", "NaN", "float")]
    [InlineData("nf/{v}", "1e999", "float")]
    public async Task A_route_number_that_is_not_finite_is_refused(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    [Theory(DisplayName = "[SEC][APIL-207 AC12] a required query double or float that is not finite answers 400")]
    [InlineData("?d=NaN&f=1", "d", "double")]
    [InlineData("?d=Infinity&f=1", "d", "double")]
    [InlineData("?d=-Infinity&f=1", "d", "double")]
    [InlineData("?d=1e999&f=1", "d", "double")]
    [InlineData("?d=1&f=NaN", "f", "float")]
    [InlineData("?d=1&f=1e39", "f", "float")]
    public async Task A_required_query_number_that_is_not_finite_is_refused(string query, string name, string type) =>
        Assert.Equal(
            Refusal($"query parameter '{name}' is required and must be a valid {type}"),
            await Get("qr", query: query));

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a non-empty route value that does not parse for a nullable typed "
                          + "parameter answers 400 naming it, and the action does not run")]
    [InlineData("ni/{v}", "x", "int")]
    [InlineData("ni/{v}", "3000000000", "int")]
    [InlineData("nl/{v}", "x", "long")]
    [InlineData("nb/{v}", "yes", "bool")]
    [InlineData("nm/{v}", "x", "decimal")]
    [InlineData("nd/{v}", "x", "double")]
    [InlineData("nf/{v}", "x", "float")]
    [InlineData("nt/{v}", "x", "datetime")]
    [InlineData("no/{v}", "x", "dateonly")]
    [InlineData("ng/{v}", "abc", "guid")]
    public async Task An_unreadable_nullable_route_value_is_refused(string route, string value, string type) =>
        Assert.Equal(Refusal($"route parameter 'v' must be a valid {type}"), await Get(route, value));

    [Theory(DisplayName = "[APIL-207 AC13] an empty or absent route value of a nullable typed parameter stays null")]
    [InlineData("ni/{v}")]
    [InlineData("nl/{v}")]
    [InlineData("nb/{v}")]
    [InlineData("nm/{v}")]
    [InlineData("nd/{v}")]
    [InlineData("nf/{v}")]
    [InlineData("nt/{v}")]
    [InlineData("no/{v}")]
    [InlineData("ng/{v}")]
    public async Task An_empty_nullable_route_value_stays_null(string route)
    {
        Assert.Equal(new Answer(200, "-", true), await Get(route, ""));
        Assert.Equal(new Answer(200, "-", true), await Get(route));
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC12][APIL-207 AC13] a non-empty query value that does not parse, or is not "
                          + "finite, for a nullable typed parameter answers 400 naming it")]
    [InlineData("?d=x", "d", "double")]
    [InlineData("?d=NaN", "d", "double")]
    [InlineData("?d=Infinity", "d", "double")]
    [InlineData("?d=-Infinity", "d", "double")]
    [InlineData("?d=1e999", "d", "double")]
    [InlineData("?f=x", "f", "float")]
    [InlineData("?f=NaN", "f", "float")]
    [InlineData("?f=1e39", "f", "float")]
    [InlineData("?i=x", "i", "int")]
    [InlineData("?i=1&i=2", "i", "int")]
    [InlineData("?i=%20", "i", "int")]
    [InlineData("?l=x", "l", "long")]
    [InlineData("?b=yes", "b", "bool")]
    [InlineData("?m=x", "m", "decimal")]
    [InlineData("?t=x", "t", "datetime")]
    [InlineData("?o=x", "o", "dateonly")]
    [InlineData("?g=abc", "g", "guid")]
    public async Task An_unreadable_nullable_query_value_is_refused(string query, string name, string type) =>
        Assert.Equal(Refusal($"query parameter '{name}' must be a valid {type}"), await Get("q", query: query));

    [Theory(DisplayName = "[APIL-207 AC13] an absent or empty query value of a nullable typed parameter stays null, "
                          + "and a nullable string takes any text")]
    [InlineData("", "-|-|-|-|-|-|-|-|-|-")]
    [InlineData("?d=&f=&i=&l=&b=&m=&t=&o=&g=&s=", "-|-|-|-|-|-|-|-|-|")]
    [InlineData("?s=NaN", "-|-|-|-|-|-|-|-|-|NaN")]
    public async Task An_empty_query_value_stays_null(string query, string seen) =>
        Assert.Equal(new Answer(200, seen, true), await Get("q", query: query));

    [Fact(DisplayName = "[APIL-207 AC13] readable nullable values reach the action")]
    public async Task Readable_values_reach_the_action() =>
        Assert.Equal(
            new Answer(200, $"1.5|2.5|3|4|True|5.5|2026|2025|{Id}|x", true),
            await Get("q", query: "?d=1.5&f=2.5&i=3&l=4&b=true&m=5.5&t=2026-01-02&o=2025-01-02&g=" + Id + "&s=x"));
}
