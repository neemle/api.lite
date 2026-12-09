using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpGateAdapterSeamTests
{
    private static string RuntimeRoot =>
        Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!;

    private static Dictionary<string, string> GateSources() =>
        Directory.GetFiles(Path.Combine(RuntimeRoot, "Mcp", "Registry", "Gate"), "*.cs")
            .ToDictionary(f => Path.GetFileName(f), f => File.ReadAllText(f));

    private static Dictionary<string, string> ClaimSources()
    {
        var sources = GateSources();
        string[][] others =
        [
            ["McpHost.cs"],
            ["Mcp", "Registry", "Wiring", "McpRuntimeCall.cs"],
            ["Mcp", "Registry", "InMemoryMcpToolRegistry.cs"],
            ["Mcp", "McpServices.cs"],
        ];
        foreach (var segments in others)
            sources[segments[^1]] = File.ReadAllText(Path.Combine([RuntimeRoot, .. segments]));
        return sources;
    }

    [Fact(DisplayName = "the one adapter file is the only file of the claim that calls McpPermission.AskAsync or "
                        + "AdmissionRefusal")]
    public void Only_the_adapter_calls_the_shared_helpers()
    {
        var calling = ClaimSources()
            .Where(x => x.Value.Contains("McpPermission.AskAsync") || x.Value.Contains("AdmissionRefusal"))
            .Select(x => x.Key);

        Assert.Equal(["McpGateAdapter.cs"], calling);
    }

    [Fact(DisplayName = "no file of the gate tree parses an id, reads the caller other than through UserId, or "
                        + "names a resource class")]
    public void The_gate_parses_nothing_and_names_no_resource_class()
    {
        var gate = GateSources();

        Assert.NotEmpty(gate);
        foreach (var text in gate.Values)
        {
            Assert.DoesNotContain("Guid.TryParse", text);
            Assert.DoesNotContain("tenant", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("scope", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Caller.", text.Replace("Caller.UserId", ""));
        }
    }
}
