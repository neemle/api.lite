namespace Neemle.ApiLite.Tests;

internal sealed record PushAsk(string? Parameters)
{
    internal string Method { get; init; } = "events/stream";

    internal string? User { get; init; } = PollRig.User;

    internal string Id { get; init; } = "1";

    internal string Accept { get; init; } = "text/event-stream";

    internal Func<CancellationToken, Task>? Gate { get; init; }

    internal Func<CancellationToken, Task>? Flush { get; init; }
}
