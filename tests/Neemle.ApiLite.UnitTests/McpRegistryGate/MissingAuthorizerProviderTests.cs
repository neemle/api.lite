// Provenance: APIL-137 PR 260 attack round 1 (reviewer-proposed, placed unchanged).
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class MissingAuthorizerProviderTests
{
    private sealed class EmptyProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    [Fact]
    public async Task Missing_authorizer_preserves_the_refusal_and_audits_once()
    {
        using var json = JsonDocument.Parse("{}");

        var call = new McpToolInvocation(
            "rt.perm",
            new EmptyProvider(),
            new McpCaller("11111111-1111-1111-1111-111111111111"),
            "2",
            json.RootElement);

        var security = new McpToolSecurity(
            McpToolAccess.Permission("items.write"));

        var recorded = 0;

        var answer = await McpRegistryGate.RefusedAsync(
            security,
            call,
            _ =>
            {
                recorded++;
                return Task.CompletedTask;
            });

        Assert.Equal(McpGateAdapter.Forbidden("2"), answer);
        Assert.Equal(1, recorded);
    }
}
