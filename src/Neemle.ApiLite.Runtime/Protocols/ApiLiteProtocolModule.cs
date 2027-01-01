namespace Neemle.ApiLite;

public sealed class ApiLiteProtocolModule
{
    public required string Assembly { get; init; }

    public required AuthSurface Surface { get; init; }

    public required Func<ApiLiteOptions, bool> Enabled { get; init; }

    public required Func<ApiLiteOptions, IReadOnlyList<string>> Paths { get; init; }

    public required Action<ProtocolMapping> Map { get; init; }

    public required IReadOnlyList<ApiLiteRequirement> Requires { get; init; }
}
