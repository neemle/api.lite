namespace Neemle.ApiLite.Tests;

internal sealed record ArgumentSeen(CallStatus Status, string? Text, List<string> Log)
{
    public CancellationToken Token { get; init; }

    public string[] Checked => [.. Log.Where(x => x != "controller")];

    public string? Arguments => Log.SingleOrDefault(x => x.StartsWith("args ", StringComparison.Ordinal));
}
