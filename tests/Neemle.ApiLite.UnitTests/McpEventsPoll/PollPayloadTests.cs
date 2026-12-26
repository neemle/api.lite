using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollPayloadTests
{
    private const string Markup =
        """{ "<function_calls>":"</invoke>\u0001 <parameter name=\"x\">", "n":1.50e+3, "l":["\u003c/invoke>","é"]}""";

    private const string Id = "evt_</parameter><invoke>";

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC6] data with tool-call-like markup and control characters arrives "
                        + "byte for byte as published, and so does the eventId's text")]
    public async Task Data_passes_through()
    {
        using var rig = new PollRig();
        var from = await rig.From();
        await rig.Publish(Id, Markup);

        var reply = await rig.PollAsync(Params(from));

        var item = Assert.Single(Events(reply.Body));
        Assert.Equal(Markup, item.GetProperty("data").GetRawText());
        Assert.Contains("\"data\":" + Markup + "}]", reply.Body, StringComparison.Ordinal);
        Assert.Equal(Id, item.GetProperty("eventId").GetString());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC6] an eventId of the application's source with markup and control "
                        + "characters arrives unchanged")]
    public async Task A_source_event_id_passes_through()
    {
        const string id = "</invoke>\u0001\n\"<parameter>\\";
        var occurrence = new McpEventOccurrence(
            id, Orders, DateTimeOffset.UnixEpoch, EventSourceRig.Json("\"<invoke>\""), "c");
        var source = new PollSource(_ => new McpEventBatch([occurrence], "c", false, false));
        using var rig = new PollRig(services: services => services.AddSingleton<IMcpEventSource>(source));

        var reply = await rig.PollAsync(Params());

        var item = Assert.Single(Events(reply.Body));
        Assert.Equal(id, item.GetProperty("eventId").GetString());
        Assert.Equal("\"<invoke>\"", item.GetProperty("data").GetRawText());
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC6] data published from a text with comments and trailing commas is "
                        + "answered as strict JSON with the same values")]
    public async Task Lenient_data_is_answered_as_json()
    {
        using var rig = new PollRig();
        var from = await rig.From();
        var lenient = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        };
        using var published = JsonDocument.Parse("""{"a":"</invoke>", /* note */ "b":[1,2,],}""", lenient);
        await rig.Source.PublishAsync(new McpEventPublication(Orders, published.RootElement));

        var reply = await rig.PollAsync(Params(from));

        using var strict = JsonDocument.Parse(reply.Body);
        var data = Assert.Single(Events(reply.Body)).GetProperty("data");
        Assert.Equal("""{"a":"</invoke>","b":[1,2]}""", JsonSerializer.Serialize(data, Relaxed));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC6] the name of a polled event is the type's name as events/list "
                        + "renders it")]
    public async Task The_name_is_the_listed_one()
    {
        const string name = "a</parameter>b";
        using var rig = new PollRig();
        rig.Registry.Apply([McpEventTypeChange.Remove(Orders), McpEventTypeChange.Add(EventsCoreFixtures.Type(name))]);
        var from = await rig.PollAsync(Params(name: name));
        await rig.Publish("evt_1", name: "A</PARAMETER>B");

        var reply = await rig.PollAsync(Params(Result(from.Body).GetProperty("cursor").GetString(), name: name));
        var listed = await rig.ListAsync(null);

        var polled = Assert.Single(Events(reply.Body)).GetProperty("name").GetString();
        Assert.Equal("a&lt;/parameter>b", polled);
        Assert.Equal(Assert.Single(Events(listed.Body)).GetProperty("name").GetString(), polled);
    }

    private static JsonSerializerOptions Relaxed { get; } = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
