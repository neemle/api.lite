using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Tests;

// What one run of the runner is given. Peers: the analyzer assemblies of the peer list; null passes no list at all.
internal sealed record RunnerInput(params string[] Sources)
{
    public string[]? Peers { get; init; }

    public string? PeerList { get; init; }

    public string[] Additional { get; init; } = [];

    public string[] Configs { get; init; } = [];

    public string[] Options { get; init; } = ["Nullable=enable"];

    public IReadOnlyList<ISourceGenerator> Generators { get; init; } =
        Neemle.ApiLite.Runner.Runner.DefaultGenerators();
}
