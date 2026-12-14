namespace Neemle.ApiLite.Tests;

internal sealed class DiscoveryFixtureHost(
    IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, string> schemas) : McpHost
{
    internal const string Zeta = "fixture_zeta";

    internal const string Upper = "fixture.Mid";

    internal const string Lower = "fixture.alpha";

    internal static readonly McpToolSpec[] Three =
    [
        new(Zeta, "Last by name.", [new("text", "string", true, "what to say")]),
        new(Lower, "Lower case.", []),
        new(Upper, "Upper case sorts first.", []),
    ];

    protected override IReadOnlyList<McpToolSpec> Catalogue => tools;

    protected override IReadOnlyDictionary<string, string> OutputSchemas => schemas;

    internal static ApiLiteMcpHostRegistration Registration(
        IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, string>? schemas = null)
    {
        var held = schemas ?? new Dictionary<string, string>();
        return new("apil93.fixture", nameof(DiscoveryFixtureHost), _ => new DiscoveryFixtureHost(tools, held));
    }
}
