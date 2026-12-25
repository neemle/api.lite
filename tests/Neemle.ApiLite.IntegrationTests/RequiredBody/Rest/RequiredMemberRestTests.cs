using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class RequiredMemberRestTests(SweepHost sweep)
{
    private static readonly string Source = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        """ + SweepRest.Counter + """
        namespace Sweep
        {
            public sealed record Line(string Sku, int Count = 1);

            public sealed record Order(
                string Name, int Size, List<Line> Lines, Dictionary<string, int>? Prices = null,
                [property: MinLength(2)] string? Code = null);

            public sealed class Tagged
            {
                public string Mode { get; init; } = "auto";
            }

            public sealed class SweepJson : Neemle.ApiLite.Tests.ReflectiveJsonContext
            {
                public static SweepJson Default { get; } = new();

                public JsonTypeInfo<Order> Order => Info<Order>();

                public JsonTypeInfo<Tagged> Tagged => Info<Tagged>();
            }

            [ApiController("required")]
            public sealed class RequiredController
            {
                [Post("order")] public Task<IResult> Take(Order body) => Ran.Saw();

                [Post("tagged")] public Task<IResult> Tag(Tagged body) => Ran.Saw();
            }
        }
        """;

    private async Task<SweepHost.Answer> Post(string mode, string body, string route = "order")
    {
        var site = await sweep.Models(Source, mode);
        return await site.Post("/api/v1/required/" + route, SweepHost.Utf8(body));
    }

    public static TheoryData<string, string, string> Violations()
    {
        var rows = new TheoryData<string, string, string>();
        foreach (var mode in new[] { "jsonlite", "stj" })
        {
            rows.Add(mode, """{"size":1,"lines":[]}""", "name is required");
            rows.Add(mode, """{"name":"a","lines":[]}""", "size is required");
            rows.Add(mode, """{"name":"a","size":null,"lines":[]}""", "size must not be null");
            rows.Add(mode, """{"name":null,"size":1,"lines":[]}""", "name must not be null");
            rows.Add(mode, """{"name":"a","size":1,"lines":[{"sku":"s"},{"count":2}]}""", "lines[1].sku is required");
            rows.Add(mode, """{"name":"a","size":1,"lines":[null]}""", "lines[0] must not be null");
            rows.Add(mode, """{"name":"a","size":1,"lines":[],"prices":{"x":null}}""", "prices.x must not be null");
        }

        return rows;
    }

    [Theory(DisplayName = "[SEC][APIL-211 AC17] a required member left out, or null where its type has none, answers "
                          + "400 naming its path, and the action does not run")]
    [MemberData(nameof(Violations))]
    public async Task A_missing_member_is_refused(string mode, string body, string violation) =>
        SweepHost.AssertRefused(await Post(mode, body), "{\"error\":\"" + violation + "\"}");

    [Theory(DisplayName = "[SEC][APIL-211 AC17] unreadable text in an unmapped member does not switch the check off")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task Unreadable_text_is_refused(string mode) => SweepHost.AssertRefused(
        await Post(mode, """{"name":"a","lines":[],"extra":"\ud800"}"""), "{\"error\":\"invalid JSON body\"}");

    [Theory(DisplayName = "[APIL-211 AC17] a body that carries its required members runs the action")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task A_complete_body_runs(string mode)
    {
        var answer = await Post(mode, """{"name":"a","size":1,"lines":[{"sku":"s"}]}""");

        Assert.Equal((200, true), (answer.Status, answer.Ran));
    }

    [Theory(DisplayName = "[APIL-211 AC17] an init member the answer asks for can be sent, and only the default JSON "
                          + "path asks for it when it is left out")]
    [InlineData("jsonlite", "{}", 400)]
    [InlineData("jsonlite", """{"mode":"manual"}""", 200)]
    [InlineData("stj", "{}", 200)]
    [InlineData("stj", """{"mode":"manual"}""", 200)]
    public async Task An_init_member_can_be_sent(string mode, string body, int status)
    {
        var answer = await Post(mode, body, "tagged");

        Assert.Equal((status, status == 200), (answer.Status, answer.Ran));
    }

    [Theory(DisplayName = "[APIL-211 AC17] a rule that refuses answers before a missing member")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task A_rule_answers_first(string mode)
    {
        var answer = await Post(mode, """{"name":"a","lines":[],"code":"x"}""");

        Assert.Equal((400, false), (answer.Status, answer.Ran));
        Assert.DoesNotContain("is required", answer.Text, StringComparison.Ordinal);
    }
}
