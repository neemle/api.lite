using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpCacheScopeTests
{
    private const string Shared = "public";
    private const string PerCaller = "private";

    private static readonly McpGeneratedToolAccess ResourceBound = new(true, null, true);

    private static readonly McpGeneratedToolAccess ResourceBoundPublic = new(false, null, true);

    private static async Task<(string Discover, string List)> ScopesAsync(VisibilityRig rig)
    {
        using var discover = JsonDocument.Parse((await rig.ModernAsync("server/discover", null)).Body);
        using var list = JsonDocument.Parse((await rig.ModernAsync("tools/list", null)).Body);
        return (
            discover.RootElement.GetProperty("result").GetProperty("cacheScope").GetString()!,
            list.RootElement.GetProperty("result").GetProperty("cacheScope").GetString()!);
    }

    private static Task<VisibilityRig> StartAsync(
        IReadOnlyList<McpToolSpec> tools, params (string Tool, McpGeneratedToolAccess Row)[] rows) =>
        VisibilityRig.StartAsync(Registration(tools, Rows(rows)));

    [Fact(DisplayName = "[UC-042][APIL-104 AC6] truth table row: a host whose every tool has a Public row answers "
                        + "public on the list and on discover")]
    public async Task No_protected_tool_is_public()
    {
        await using var rig = await StartAsync(Specs(Open, Bare), (Open, Public), (Bare, Public));

        Assert.Equal((Shared, Shared), await ScopesAsync(rig));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC6] truth table row: a protected generated tool (authenticated, "
                          + "permission, or resource bound under any row) makes the list private")]
    [InlineData("authenticated")]
    [InlineData("permission")]
    [InlineData("bound")]
    [InlineData("bound-public")]
    public async Task A_protected_generated_tool_is_private(string kind)
    {
        var row = kind switch
        {
            "authenticated" => Authenticated,
            "permission" => Permission,
            "bound" => ResourceBound,
            _ => ResourceBoundPublic,
        };
        await using var rig = await StartAsync(Specs(Open, Guarded), (Open, Public), (Guarded, row));

        Assert.Equal((PerCaller, PerCaller), await ScopesAsync(rig));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC6] truth table row: a base tool with no ToolAccess row (a host "
                        + "whose Catalogue may differ per caller, no rows) makes the list private, and still lists it")]
    public async Task A_base_tool_without_a_row_is_private()
    {
        await using var rig = await StartAsync(Specs(Open, Bare), (Open, Public));

        Assert.Equal((PerCaller, PerCaller), await ScopesAsync(rig));
        Assert.Equal(
            [Bare, Open], VisibilityCallers.NamesOf((await rig.ModernAsync("tools/list", null)).Body));
    }

    [Fact(DisplayName = "[UC-042][APIL-104 AC6] truth table row: an empty catalogue with no registry entry is public")]
    public async Task An_empty_catalogue_is_public()
    {
        await using var rig = await StartAsync([]);

        Assert.Equal((Shared, Shared), await ScopesAsync(rig));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC6] truth table rows: a non-Public runtime entry only (an "
                          + "authenticated one, a permission one, a Public one behind a host gate) is private, "
                          + "a Public one with no gate is public")]
    [InlineData("authenticated", PerCaller)]
    [InlineData("permission", PerCaller)]
    [InlineData("gated", PerCaller)]
    [InlineData("open", Shared)]
    public async Task A_runtime_entry_decides_alone(string kind, string expected)
    {
        await using var rig = await VisibilityRig.StartAsync(
            Registration([], Rows()),
            services: services => services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>());
        rig.Registry.Add(kind switch
        {
            "authenticated" => McpGateRig.Entry("rt.tool", McpToolAccess.Authenticated),
            "permission" => McpGateRig.Entry("rt.tool", McpToolAccess.Permission(Needed)),
            "gated" => McpGateRig.Entry("rt.tool", McpToolAccess.Public, _ => Task.FromResult(true)),
            _ => McpGateRig.Entry("rt.tool", McpToolAccess.Public),
        });

        Assert.Equal((expected, expected), await ScopesAsync(rig));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC6] truth table row: the scope follows the registry as it changes, "
                        + "a protected entry added makes it private and removed makes it public again")]
    public async Task The_scope_follows_the_registry()
    {
        await using var rig = await StartAsync(Specs(Open), (Open, Public));
        var before = await ScopesAsync(rig);

        rig.Registry.Add(McpGateRig.Entry("rt.tool", McpToolAccess.Authenticated));
        var added = await ScopesAsync(rig);
        rig.Registry.Remove("rt.tool");
        var removed = await ScopesAsync(rig);

        Assert.Equal(((Shared, Shared), (PerCaller, PerCaller), (Shared, Shared)), (before, added, removed));
    }

    [Fact(DisplayName = "[UC-042][APIL-104 AC6] truth table row: a protected generated tool the registry removes is "
                        + "no longer listed, so the list is the same for every caller and public")]
    public async Task A_removed_protected_tool_leaves_a_public_list()
    {
        await using var rig = await StartAsync(Specs(Open, Signed), (Open, Public), (Signed, Authenticated));
        var before = await ScopesAsync(rig);

        rig.Registry.Remove(Signed);
        var after = await ScopesAsync(rig);

        Assert.Equal(((PerCaller, PerCaller), (Shared, Shared)), (before, after));
    }
}
