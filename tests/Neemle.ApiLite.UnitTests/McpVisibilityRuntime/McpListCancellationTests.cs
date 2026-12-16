using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpListCancellationTests
{
    private const string Read = "items.read";

    private const string Write = "items.write";

    private static VisibilityHost Host() => new(
        Specs("g.read", "g.write"),
        Rows(
            ("g.read", new McpGeneratedToolAccess(true, Read, false)),
            ("g.write", new McpGeneratedToolAccess(true, Write, false))));

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6 AC9] a request that is already cancelled aborts the list and the "
                        + "authorizer is not asked at all")]
    public async Task A_cancelled_request_asks_nothing()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var authorizer = StubAuthorizer.Granting;
        await using var world = new RuntimeWorld(authorizer, aborted: source.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.ListAsync(Host(), Granted));

        Assert.Empty(authorizer.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6 AC9] a request cancelled while the first question is open stops "
                        + "the list before the next question: the list is aborted, not answered")]
    public async Task Cancellation_stops_the_next_question()
    {
        using var source = new CancellationTokenSource();
        var authorizer = new StubAuthorizer((_, _) =>
        {
            source.Cancel();
            return Task.FromResult(true);
        });
        await using var world = new RuntimeWorld(authorizer, aborted: source.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.ListAsync(Host(), Granted));

        Assert.Single(authorizer.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6 AC9] an authorizer that throws after the request was cancelled "
                        + "ends in cancellation, whatever it threw, and never answers a list")]
    public async Task A_failure_after_cancellation_is_cancellation()
    {
        using var source = new CancellationTokenSource();
        var authorizer = new StubAuthorizer((_, _) =>
        {
            source.Cancel();
            throw new InvalidOperationException(Failures.Secret);
        });
        await using var world = new RuntimeWorld(authorizer, aborted: source.Token);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => world.ListAsync(Host(), Granted));

        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.DoesNotContain(Failures.Secret, failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6] an authorizer that cancels ITSELF (the request is not cancelled) "
                        + "omits the tool and the list still answers")]
    public async Task The_authorizers_own_cancellation_omits_the_tool()
    {
        var authorizer = StubAuthorizer.Throwing(new OperationCanceledException(Failures.Secret));
        await using var world = new RuntimeWorld(authorizer);
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));

        var wire = await world.ListAsync(Host(), Granted);

        Assert.Empty(VisibilityCallers.NamesOf(wire));
        Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
    }
}
