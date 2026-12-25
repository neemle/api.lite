using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourceWiringTests
{
    private sealed class HostSource : IMcpEventSource
    {
        public ValueTask<McpEventOccurrence> PublishAsync(
            McpEventPublication publication, CancellationToken cancellationToken = default) => default;

        public ValueTask<McpEventBatch> ReadAsync(
            McpEventRead read, CancellationToken cancellationToken = default) => default;
    }

    private sealed class FailingRandom(int first, int failures = int.MaxValue) : McpRandomSource
    {
        private int drawn;

        internal override void Fill(Span<byte> destination)
        {
            var past = drawn++ - first;
            if (past >= 0 && past < failures) throw new CryptographicException("no randomness");
            destination.Fill(1);
        }
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165] one failed draw makes no source: of the drawn key, of the "
        + "position after it, and of the position under the host's key")]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Construction_fails_closed(bool hostKey, int draws)
    {
        var options = new McpOptions { EventCursorKey = hostKey ? Key : default(ReadOnlyMemory<byte>) };
        var random = new FailingRandom(draws, 1);

        var failure = Assert.Throws<CryptographicException>(() => new InMemoryMcpEventSource(options, random));

        Assert.Equal("no randomness", failure.Message);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165] when the random source fails after construction, a publication "
        + "without an event id throws and stores nothing")]
    public async Task A_publication_without_an_id_fails_closed()
    {
        var source = Source(random: new FailingRandom(1));
        var first = await From(source);

        await Assert.ThrowsAsync<CryptographicException>(() => Publish(source));
        var rings = source.RingCount;
        await Publish(source, id: "given");
        await Assert.ThrowsAsync<CryptographicException>(() => Publish(source));

        Assert.Equal(0, rings);
        Assert.Equal(["given"], Ids(await Read(source, first)));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC3] the defaults of the event source options")]
    public void The_defaults()
    {
        var options = new McpOptions();

        Assert.Equal(
            (256, 65536, 1000, 86400000, 8192, 16, 0),
            (options.EventRingCapacity, options.EventPayloadMaxBytes, options.EventMaxEventsBound,
                options.EventMaxAgeMsBound, options.EventArgumentsMaxBytes, options.EventArgumentsMaxDepth,
                options.EventCursorKey.Length));
    }

    [Theory(DisplayName = "[UC-045] [APIL-165 AC3] every count and size option is over zero")]
    [InlineData(0)]
    [InlineData(-1)]
    public void The_options_are_over_zero(int value)
    {
        var options = new McpOptions();
        Action[] setters =
        [
            () => options.EventRingCapacity = value, () => options.EventPayloadMaxBytes = value,
            () => options.EventMaxEventsBound = value, () => options.EventMaxAgeMsBound = value,
            () => options.EventArgumentsMaxBytes = value, () => options.EventArgumentsMaxDepth = value,
        ];

        Assert.All(setters, set => Assert.Throws<ArgumentOutOfRangeException>(set));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.EventArgumentsMaxDepth = 65);
        Assert.Equal((256, 16), (options.EventRingCapacity, options.EventArgumentsMaxDepth));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC3] without a set key the source draws 32 bytes and a position; "
        + "with one it draws the position alone")]
    public void The_random_draws()
    {
        var own = new EventSourceRandom(1);
        var set = new EventSourceRandom(1);

        _ = new InMemoryMcpEventSource(new McpOptions(), own);
        _ = new InMemoryMcpEventSource(new McpOptions { EventCursorKey = Key }, set);

        Assert.Equal([32, 8], own.Asked);
        Assert.Equal([8], set.Asked);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] the options are read once, when the source is made")]
    public async Task The_options_are_a_snapshot()
    {
        var options = new McpOptions { EventRingCapacity = 1 };
        var source = new InMemoryMcpEventSource(options);
        options.EventRingCapacity = 9;
        options.EventPayloadMaxBytes = 1;
        var first = await From(source);

        await Publish(source);
        await Publish(source);

        Assert.Single((await Read(source, first)).Events);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] the default source is one in-memory source made with the host's options")]
    public async Task The_registered_source()
    {
        using var provider = new ServiceCollection()
            .AddApiLite(options => options.Mcp.EventRingCapacity = 1).BuildServiceProvider();
        var source = provider.GetRequiredService<IMcpEventSource>();
        var first = await From(source);

        await Publish(source);
        await Publish(source);

        Assert.IsType<InMemoryMcpEventSource>(source);
        Assert.Same(source, provider.GetRequiredService<IMcpEventSource>());
        Assert.True((await Read(source, first)).Truncated);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] a source the host registered before or after the library replaces it")]
    public void The_host_replaces_the_source()
    {
        var host = new HostSource();
        var before = new ServiceCollection().AddSingleton<IMcpEventSource>(host).AddApiLite();
        var after = new ServiceCollection().AddApiLite().AddSingleton<IMcpEventSource>(host);
        using var one = before.BuildServiceProvider();
        using var two = after.BuildServiceProvider();

        Assert.Same(host, one.GetRequiredService<IMcpEventSource>());
        Assert.Same(host, two.GetRequiredService<IMcpEventSource>());
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] the request and answer records compare by value")]
    public void The_records_are_values()
    {
        var data = Json("{}");
        var occurrence = new McpEventOccurrence("e", "o", DateTimeOffset.UnixEpoch, data, "c");
        var publication = new McpEventPublication("o", data) { Arguments = default(JsonElement?), EventId = "e" };

        Assert.Equal(occurrence, occurrence with { });
        Assert.Equal(("o", "e", null), (publication.Name, publication.EventId, publication.Arguments));
    }
}
