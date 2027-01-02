using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredDefaultTests
{
    private const string Id = "33333333-3333-3333-3333-333333333333";
    private const string NoId = "00000000-0000-0000-0000-000000000000";

    private const string Source = """
        #nullable enable
        using System;
        using System.Globalization;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Shop
        {
            public static class Seen
            {
                public static Task<Outcome<int>> Ran(params object?[] values)
                {
                    OperationScript.Current.Log.Add("args " + string.Join("|", values.Select(Show)));
                    return OperationScript.Current.Answer(1);
                }

                private static string Show(object? value) => value switch
                {
                    null => "null",
                    string text => "'" + text + "'",
                    IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString()!,
                };
            }

            [ApiController("d")]
            public sealed class Defaults
            {
                public const int Size = 20;
                public const string Word = "a \"word\"";

                [Grpc] [Get("numbers")]
                public Task<Outcome<int>> Numbers(
                    int? page = 5, int size = Size, long big = 5000000000, double? ratio = 1.5, decimal price = 2.5m) =>
                    Seen.Ran(page, size, big, ratio, price);

                [Grpc] [Get("others")]
                public Task<Outcome<int>> Others(
                    string? q = Word, string name = "", bool flag = true, float part = 0.25f, Guid id = default) =>
                    Seen.Ran(q, name, flag, part, id);

                [Grpc] [Get("empty")]
                public Task<Outcome<int>> Empty(
                    DateOnly day = default, string? s = null, Guid? g = null, DateOnly? d = null, int? n = null) =>
                    Seen.Ran(day.DayNumber, s, g, d, n);

                [Grpc] [Get("route/{page?}")]
                public Task<Outcome<int>> Routed(int page = 7) => Seen.Ran(page);

                [Grpc] [Get("named/{name?}")]
                public Task<Outcome<int>> Named(string name = "anon") => Seen.Ran(name);

                [Grpc] [Get("limited")]
                public Task<Outcome<int>> Limited([ApiParam("limit", Minimum = 3)] int limit = 1) => Seen.Ran(limit);
            }
        }
        """;

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Generated = new(() =>
    {
        var run = OperationCallFixture.Generate(Source, BuildProperties.None, OperationCallFixture.Application());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run;
    });

    private static readonly Lazy<Assembly> Built = new(() => GeneratedFixture.Load(Generated.Value));

    [Theory(DisplayName = "[APIL-240 AC7] an omitted parameter takes its declared default on REST and on the call")]
    [InlineData("Numbers", "numbers", "", "args 5|20|5000000000|1.5|2.5")]
    [InlineData("Others", "others", "", "args 'a \"word\"'|''|True|0.25|" + NoId)]
    [InlineData("Empty", "empty", "", "args 0|null|null|null|null")]
    [InlineData("Routed", "route/{page?}", "", "args 7")]
    [InlineData("Named", "named/{name?}", "", "args 'anon'")]
    [InlineData("Limited", "limited", "", "args 1")]
    [InlineData("Numbers", "numbers", "page=&size=&price=", "args 5|20|5000000000|1.5|2.5")]
    public Task An_omitted_value(string action, string route, string sent, string ran) =>
        Taken(action, route, sent, ran);

    [Theory(DisplayName = "[APIL-240 AC7] a sent value is bound over the declared default")]
    [InlineData("Numbers", "numbers", "page=9&size=1&big=2&ratio=3.5&price=4", "args 9|1|2|3.5|4")]
    [InlineData("Others", "others", "q=a&name=b&flag=false&part=1&id=" + Id, "args 'a'|'b'|False|1|" + Id)]
    [InlineData("Others", "others", "q=", "args ''|''|True|0.25|" + NoId)]
    [InlineData("Routed", "route/{page?}", "page=3", "args 3")]
    [InlineData("Named", "named/{name?}", "name=x", "args 'x'")]
    [InlineData("Limited", "limited", "limit=4", "args 4")]
    public Task A_sent_value(string action, string route, string sent, string ran) =>
        Taken(action, route, sent, ran);

    [Theory(DisplayName = "[APIL-240 AC7] a value that does not parse is refused with 400, never replaced")]
    [InlineData("Numbers", "numbers", "page=x", "query parameter 'page' must be a valid int")]
    [InlineData("Numbers", "numbers", "size=x", "query parameter 'size' must be a valid int")]
    [InlineData("Numbers", "numbers", "ratio=NaN", "query parameter 'ratio' must be a valid double")]
    [InlineData("Others", "others", "flag=yes", "query parameter 'flag' must be a valid bool")]
    [InlineData("Routed", "route/{page?}", "page=x", "route parameter 'page' must be a valid int")]
    public async Task An_unreadable_value(string action, string route, string sent, string text)
    {
        var rest = await Rest(route, sent);
        var call = await Call(action, sent);

        Assert.Equal(400, rest.Status);
        using var answer = JsonDocument.Parse(rest.Body);
        Assert.Equal(text, answer.RootElement.GetProperty("error").GetString());
        Assert.Equal(CallStatus.BadRequest, call.Result.Status);
        Assert.Equal(text, call.Result.Text);
        Assert.DoesNotContain(rest.Log, x => x.StartsWith("args", StringComparison.Ordinal));
        Assert.DoesNotContain(call.Log, x => x.StartsWith("args", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[APIL-240 AC7] a sent value is judged by the rule of its parameter, the default is not")]
    [InlineData("limit=1")]
    [InlineData("limit=2")]
    public async Task A_sent_value_below_a_bound(string sent)
    {
        var rest = await Rest("limited", sent);
        var call = await Call("Limited", sent);

        Assert.Equal(400, rest.Status);
        Assert.Equal(CallStatus.BadRequest, call.Result.Status);
    }

    [Fact(DisplayName = "[APIL-240 AC7] the OpenAPI document publishes a defaulted query parameter as optional")]
    public void A_defaulted_parameter_is_published_optional()
    {
        var document = Generated.Value.Text("ApiLite.OpenApi.g.cs").Replace("\\", "", StringComparison.Ordinal);

        foreach (var name in new[] { "size", "big", "flag", "limit" })
            Assert.Contains(
                "\"name\":\"" + name + "\",\"in\":\"query\",\"required\":false", document,
                StringComparison.Ordinal);
    }

    private static async Task Taken(string action, string route, string sent, string ran)
    {
        var rest = await Rest(route, sent);
        var call = await Call(action, sent);

        Assert.Equal(200, rest.Status);
        Assert.Contains(ran, rest.Log);
        Assert.Equal(CallStatus.Ok, call.Result.Status);
        Assert.Contains(ran, call.Log);
    }

    private static Dictionary<string, StringValues> Values(string sent) =>
        sent.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .ToDictionary(x => x[0], x => new StringValues(x[1]), StringComparer.OrdinalIgnoreCase);

    private static async Task<(int Status, byte[] Body, IReadOnlyList<string> Log)> Rest(string route, string sent)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var values = Values(sent);
        foreach (var (name, value) in values.Where(x => route.Contains("{" + x.Key, StringComparison.Ordinal)).ToList())
        {
            context.Request.RouteValues[name] = value.ToString();
            values.Remove(name);
        }

        context.Request.Query = new QueryCollection(values);
        var answer = await OperationCallFixture.Rest(Built.Value, "/api/v1/d/" + route, context);
        return (answer.StatusCode, answer.Body, script.Log);
    }

    private static async Task<(CallResult Result, IReadOnlyList<string> Log)> Call(string action, string sent)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var method = OperationCallFixture.Find(Built.Value, "Defaults_" + action);
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(Values(sent), null), CancellationToken.None])!;

        return (result, script.Log);
    }
}
