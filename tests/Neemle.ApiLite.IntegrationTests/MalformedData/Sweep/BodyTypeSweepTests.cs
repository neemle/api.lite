using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class BodyTypeSweepTests(SweepHost sweep)
{
    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        """;

    private const string Inherited = """

            public class Marked
            {
                [McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; set; }
            }

            public sealed class Item : Marked
            {
                public string? Title { get; set; }
            }
        }
        """;

    private static readonly string Codec = Usings + SweepRest.Counter + """
        namespace Sweep
        {
            public record struct Slim([property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields);

            public sealed record Held([property: McpConfiguredMap] ConfiguredFieldMap? Fields);

            [ApiController("marked")]
            public sealed class MarkedController
            {
                [Post("inherited")] public Task<IResult> One(Item body) => Ran.Saw();

                [Post("wrapped")] public Task<IResult> Two(Slim? body) => Ran.Saw();

                [Post("bound")] public Task<IResult> Three(Held body) => Ran.Saw();
            }
        """ + Inherited;

    private static readonly string Context = Usings + SweepRest.Counter + """
        namespace Sweep
        {
            public sealed class Strict
            {
                private int count;

                public int Count
                {
                    get => count;
                    set => count = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
                }
            }

            public sealed record Odd(string? Title, ConfiguredFieldMap? Map, Strict? Strict);

            public sealed class SweepJson : Neemle.ApiLite.Tests.ReflectiveJsonContext
            {
                public static SweepJson Default { get; } = new();

                public JsonTypeInfo<Odd> Odd => Info<Odd>();

                public JsonTypeInfo<Item> Item => Info<Item>();
            }

            [ApiController("marked")]
            public sealed class MarkedController
            {
                [Post("inherited")] public Task<IResult> One(Item body) => Ran.Saw();

                [Post("odd")] public Task<IResult> Two(Odd body) => Ran.Saw();
            }
        """ + Inherited;

    private async Task<SweepHost.Answer> Post(string source, string mode, string route, string body)
    {
        var site = await sweep.Models(source, mode);
        return await site.Post("/api/v1/marked/" + route, SweepHost.Utf8(body));
    }

    private static void RefusedNaming(string named, SweepHost.Answer answer)
    {
        Assert.Equal((400, false), (answer.Status, answer.Ran));
        Assert.Contains(named, answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a marked container is held to its kinds on REST when it is inherited, "
                          + "inside a nullable struct body, or a ConfiguredFieldMap")]
    [InlineData("inherited", "{\"fields\":{\"color\":[\"red\"]}}", "'fields.color' is an array")]
    [InlineData("wrapped", "{\"fields\":{\"color\":[\"red\"]}}", "'fields.color' is an array")]
    [InlineData("bound", "{\"fields\":{\"color\":[\"red\"]}}", "'fields.color' is an array")]
    [InlineData("bound", "{\"fields\":{\"place\":{\"k\":\"v\"}}}", "'fields.place' is an object")]
    public async Task A_marked_container_refuses_what_it_does_not_admit(string route, string body, string named) =>
        RefusedNaming(named, await Post(Codec, "jsonlite", route, body));

    [Theory(DisplayName = "[APIL-208 AC15] a marked container of scalars still reaches the action")]
    [InlineData("inherited")]
    [InlineData("wrapped")]
    [InlineData("bound")]
    public async Task A_marked_container_of_scalars_passes(string route)
    {
        var answer = await Post(Codec, "jsonlite", route, "{\"fields\":{\"color\":\"red\"}}");

        Assert.Equal((200, true), (answer.Status, answer.Ran));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC14] under System.Text.Json a member the serializer cannot read, or one "
                          + "that refuses its value, answers 400 invalid JSON body")]
    [InlineData("{\"map\":{\"k\":\"v\"}}")]
    [InlineData("{\"strict\":{\"count\":-1}}")]
    public async Task A_member_the_context_cannot_read_is_refused(string body) =>
        SweepHost.AssertRefused(await Post(Context, "stj", "odd", body), "{\"error\":\"invalid JSON body\"}");

    [Fact(DisplayName = "[APIL-208 AC14] under System.Text.Json the same body without them reaches the action, and an "
                        + "inherited container is checked")]
    public async Task The_context_body_still_reads()
    {
        var accepted = await Post(Context, "stj", "odd", "{\"title\":\"t\",\"strict\":{\"count\":1}}");

        Assert.Equal((200, true), (accepted.Status, accepted.Ran));
        RefusedNaming(
            "'fields.color' is an array",
            await Post(Context, "stj", "inherited", "{\"fields\":{\"color\":[\"red\"]}}"));
    }
}
