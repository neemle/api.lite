using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class RouteQuerySweepTests(SweepHost sweep)
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    private static readonly Dictionary<string, string[]> Bad = new()
    {
        ["guid"] = ["x", "%20", Id + "0"],
        ["bool"] = ["x", "1"],
        ["int"] = ["x", "3000000000", "1.5"],
        ["long"] = ["x", "9223372036854775808"],
        ["double"] = ["x", "NaN", "1e999"],
        ["float"] = ["x", "Infinity", "1e39"],
        ["decimal"] = ["x", "1e999"],
        ["datetime"] = ["x", "2026-02-30"],
        ["dateonly"] = ["x", "2026-02-30"],
    };

    public static TheoryData<string, string> Values()
    {
        var rows = new TheoryData<string, string>();
        foreach (var (kind, _) in SweepRest.Kinds)
        foreach (var value in Bad[kind]) rows.Add(kind, value);
        return rows;
    }

    private async Task<SweepHost.Answer> Get(string path) =>
        await (await sweep.Rest("jsonlite")).Get("/api/v1/sweep/" + path);

    private async Task Refused(string path, string message)
    {
        var answer = await Get(path);

        Assert.Equal((400, ValidationResponse.ErrorBody(message), false), (answer.Status, answer.Text, answer.Ran));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a malformed route or query value of every typed parameter, "
                          + "required and nullable, answers 400 naming it, and the action does not run")]
    [MemberData(nameof(Values))]
    public async Task A_malformed_typed_value_is_refused(string kind, string value)
    {
        foreach (var required in new[] { "rr", "rn" })
        {
            var answer = await Get($"{required}/{kind}/{value}");
            Assert.Equal((400, RouteRefusal.Body("v", kind), false), (answer.Status, answer.Text, answer.Ran));
        }

        await Refused($"qr/{kind}?v={value}", $"query parameter 'v' is required and must be a valid {kind}");
        await Refused($"qn/{kind}?v={value}", $"query parameter 'v' must be a valid {kind}");
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a single-valued query key sent more than once answers 400, strings "
                          + "included, when the joined text would read")]
    [InlineData("many?s=a&s=b", "s")]
    [InlineData("many?s=a&S=a", "s")]
    [InlineData("many?s=&s=", "s")]
    [InlineData("one?s=a&s=b&d=1", "s")]
    public Task A_repeated_key_is_refused(string path, string name) => Refused(path, ApiParams.Repeated(name));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a repeated key whose joined text does not parse keeps the parse "
                          + "refusal")]
    [InlineData("many?i=1&i=2", "query parameter 'i' must be a valid int")]
    [InlineData("many?g=" + Id + "&g=" + Id, "query parameter 'g' must be a valid guid")]
    [InlineData("many?b=true&b=true", "query parameter 'b' must be a valid bool")]
    [InlineData("many?d=1&d=5", "query parameter 'd' must be a valid double")]
    [InlineData("many?m=1&m=5", "query parameter 'm' must be a valid decimal")]
    [InlineData("one?s=a&d=1&d=5", "query parameter 'd' is required and must be a valid double")]
    public Task A_repeated_key_that_does_not_parse_keeps_its_refusal(string path, string message) =>
        Refused(path, message);

    [Theory(DisplayName = "[APIL-208 AC15] a list parameter takes a repeated key, and one occurrence is unchanged")]
    [InlineData("many?tags=a&tags=b")]
    [InlineData("many?s=a&d=1.5&m=2&i=3&b=true&g=" + Id)]
    public async Task A_list_and_a_single_occurrence_are_unchanged(string path)
    {
        var answer = await Get(path);

        Assert.Equal((200, true), (answer.Status, answer.Ran));
    }
}
