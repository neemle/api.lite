using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal sealed class LegacyPinHost : McpHost
{
    internal const string Zeta = "pin_zeta";
    internal const string Alpha = "pin_alpha";
    internal const string Mid = "pin_mid";

    internal static ApiLiteMcpHostRegistration Registration { get; } =
        new("apil77.legacy.pins", nameof(LegacyPinHost), _ => new LegacyPinHost());

    protected override IReadOnlyList<McpToolSpec> Catalogue { get; } =
    [
        new(Zeta, "Echoes the text.", [new("text", "string", true, "what to echo")]),
        new(Alpha, "Counts.", [new("count", "integer", false, null)]),
        new(Mid, "Does nothing.", []),
    ];

    protected override IReadOnlyDictionary<string, string> OutputSchemas { get; } =
        new Dictionary<string, string> { [Alpha] = "{\"type\":\"object\"}" };

    internal static void Configure(ApiLiteOptions options)
    {
        options.McpServerName = "pin-server";
        options.Version = "1.2.3";
    }

    protected override Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
        name switch
        {
            Zeta => Text(id, "echo: " + arguments.GetProperty("text").GetString()),
            Alpha => Text(id, "counted"),
            Mid => Text(id, "idle"),
            _ => null,
        };

    private static Task<string> Text(string id, string text) => Task.FromResult(McpWire.ToolText(id, text));
}
