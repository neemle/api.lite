using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnsubscribeTests
{
    private const string Removed = "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"resultType\":\"complete\"}}";

    private const string Unknown =
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32023,\"message\":\"NotFound\","
        + "\"data\":{\"kind\":\"subscription\"}}}";

    [Fact(DisplayName = "[UC-045] [APIL-118 AC6] unsubscribe removes the subscription; an unknown key is NotFound")]
    public async Task Removes_the_subscription()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync(IntakeRig.Subscribe(more: "\"arguments\":{\"a\":1,\"b\":2}"));
        var parameters = IntakeRig.Unsubscribe(more: "\"arguments\":{\"b\":2,\"a\":1}");

        var first = await rig.UnsubscribeAsync(parameters);
        var second = await rig.UnsubscribeAsync(parameters);

        Assert.Equal((200, 200), (first.Status, second.Status));
        GoldenJson.AssertByteExact(Removed, first.Body);
        GoldenJson.AssertByteExact(Unknown, second.Body);
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC6] another principal gets the unknown-key answer and the "
                        + "subscription stays")]
    public async Task Another_principal()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();

        var reply = await rig.UnsubscribeAsync(user: EventsCoreFixtures.Other);

        GoldenJson.AssertByteExact(Unknown, reply.Body);
        Assert.Single(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118 AC6] an anonymous caller is refused with -32024")]
    public async Task Anonymous()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();

        var reply = await rig.UnsubscribeAsync(user: null);

        Assert.Contains("\"code\":-32024,", reply.Body, StringComparison.Ordinal);
        Assert.Single(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC6] an owner can leave an event type that is gone")]
    public async Task A_removed_type()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();
        rig.Registry.Remove("orders");

        var reply = await rig.UnsubscribeAsync();

        GoldenJson.AssertByteExact(Removed, reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC6] the name of a type that is gone is taken in any casing")]
    public async Task A_removed_type_in_another_casing()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync(IntakeRig.Subscribe("ORDERS"));
        rig.Registry.Remove("orders");

        var reply = await rig.UnsubscribeAsync(IntakeRig.Unsubscribe("Orders"));

        GoldenJson.AssertByteExact(Removed, reply.Body);
        Assert.Empty(await rig.HeldAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC5] an expired subscription is unknown")]
    public async Task An_expired_subscription()
    {
        using var rig = new IntakeRig();
        await rig.SubscribeAsync();
        rig.Clock.Advance(TimeSpan.FromHours(1));

        var reply = await rig.UnsubscribeAsync();

        GoldenJson.AssertByteExact(Unknown, reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-118 AC6] params that cannot be taken answer 400 -32602")]
    [InlineData("{\"name\":\"orders\"}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{\"url\":7}}")]
    [InlineData("{\"name\":\"orders\",\"delivery\":{},\"delivery\":{}}")]
    public async Task Bad_params(string parameters)
    {
        using var rig = new IntakeRig();

        var reply = await rig.UnsubscribeAsync(parameters);

        Assert.Equal(400, reply.Status);
        Assert.Contains("\"code\":-32602,", reply.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC7] the default store is in memory and not durable")]
    public void The_default_store()
    {
        using var rig = new IntakeRig();

        Assert.IsType<InMemoryMcpWebhookStore>(rig.Store);
        Assert.False(rig.Store.IsDurable);
    }

    [Theory(DisplayName = "[UC-045] [APIL-118 AC7] a host store wins, registered before or after the library")]
    [InlineData(true)]
    [InlineData(false)]
    public void A_host_store_wins(bool before)
    {
        var mine = new InMemoryMcpWebhookStore();
        var services = new ServiceCollection().AddLogging();
        if (before) services.AddSingleton<IMcpWebhookStore>(mine);
        services.AddApiLite();
        if (!before) services.AddSingleton<IMcpWebhookStore>(mine);
        using var provider = services.BuildServiceProvider();

        Assert.Same(mine, provider.GetRequiredService<IMcpWebhookStore>());
    }

    [Fact(DisplayName = "[UC-045] [APIL-118 AC7] the in-memory store moves a held cursor, drops the expired and grants "
                        + "one claim at a time")]
    public async Task The_in_memory_store()
    {
        var store = new InMemoryMcpWebhookStore();
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var kept = Subscription("sub_kept");
        await store.SaveAsync(kept);
        await store.SaveAsync(Subscription("sub_gone") with { RefreshBefore = now });

        Assert.True(await store.SaveCursorAsync("sub_kept", "c0", "moved"));
        Assert.False(await store.SaveCursorAsync("sub_kept", "c0", "stale"));
        Assert.False(await store.SaveCursorAsync("sub_none", "c0", "moved"));
        Assert.False(await store.RemoveRevisionAsync("sub_kept", "other"));
        Assert.False(await store.RemoveRevisionAsync("sub_none", ""));
        await store.SaveAsync(Subscription("sub_judged") with { Revision = "r1" });
        Assert.True(await store.RemoveRevisionAsync("sub_judged", "r1"));
        Assert.Null(await store.FindAsync("sub_judged"));
        var active = await store.ListActiveAsync(now);
        var claim = await store.TryClaimAsync("sub_kept");
        var taken = await store.TryClaimAsync("sub_kept");
        await claim!.DisposeAsync();
        var next = await store.TryClaimAsync("sub_kept");
        await claim.DisposeAsync();
        var still = await store.TryClaimAsync("sub_kept");

        Assert.Equal("moved", Assert.Single(active).Cursor);
        Assert.Null(await store.FindAsync("sub_gone"));
        Assert.Null(await store.FindAsync("sub_none"));
        Assert.Null(taken);
        Assert.NotNull(next);
        Assert.Null(still);
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.SaveAsync(null!));
    }

    [Theory(DisplayName = "[UC-045] [APIL-118 AC5] the ttl options default to 3600000, 60000 and 86400000 and are "
                          + "over zero")]
    [InlineData(0)]
    [InlineData(-1)]
    public void The_ttl_options(int bad)
    {
        var options = new McpOptions();

        Assert.Equal(
            (3600000, 60000, 86400000),
            (options.WebhookTtlMs, options.WebhookTtlMinMs, options.WebhookTtlMaxMs));
        options.WebhookTtlMs = 2;
        options.WebhookTtlMinMs = 1;
        options.WebhookTtlMaxMs = 3;
        Assert.Equal((2, 1, 3), (options.WebhookTtlMs, options.WebhookTtlMinMs, options.WebhookTtlMaxMs));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookTtlMs = bad);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookTtlMinMs = bad);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.WebhookTtlMaxMs = bad);
    }

    private static McpWebhookSubscription Subscription(string id) => new(
        id, new McpCaller(IntakeRig.User), "orders", "{}", new Uri(IntakeRig.Url), IntakeRig.Secret, "c0");
}
