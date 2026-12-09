using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpGateStartupTests
{
    private static McpRuntimeTool Asking(string name) =>
        McpGateRig.Entry(name, McpToolAccess.Permission("things.read"));

    private static ServiceProvider Provider(bool authorizer, bool scoped = false)
    {
        var services = new ServiceCollection();
        if (authorizer && scoped) services.AddScoped<IAuthorizer, McpSecurityFixtures.Authorizer>();
        if (authorizer && !scoped) services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
        return services.AddApiLite().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact(DisplayName = "[SEC][UC-047] registering a Permission entry with no IAuthorizer registered is refused "
                        + "naming Neemle.ApiLite.IAuthorizer and the tool, and nothing is published")]
    public void A_permission_entry_needs_the_authorizer()
    {
        using var provider = Provider(authorizer: false);
        var registry = provider.GetRequiredService<IMcpToolRegistry>();

        var refused = McpRegistryFixtures.Refusal(() => registry.Add(Asking("needs.perm")));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", refused.Message);
        Assert.Contains("'needs.perm'", refused.Message);
        Assert.Equal(0, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    [Fact(DisplayName = "[SEC][UC-047] a batch with one Permission entry and no IAuthorizer is refused whole: the "
                        + "other changes are not published either")]
    public void A_refused_batch_publishes_nothing()
    {
        using var provider = Provider(authorizer: false);
        var registry = provider.GetRequiredService<IMcpToolRegistry>();
        McpToolChange[] batch = [McpToolChange.Add(McpGateRig.Entry("fine", McpToolAccess.Public)),
            McpToolChange.Add(Asking("needs.perm"))];

        var refused = McpRegistryFixtures.Refusal(() => registry.Apply(batch));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", refused.Message);
        Assert.Equal(0, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    [Fact(DisplayName = "[SEC][UC-047] replacing a runtime entry by a Permission entry with no IAuthorizer is "
                        + "refused and the entry stays as it was")]
    public void A_replacement_is_checked_too()
    {
        using var provider = Provider(authorizer: false);
        var registry = provider.GetRequiredService<IMcpToolRegistry>();
        registry.Add(McpGateRig.Entry("swap", McpToolAccess.Authenticated));

        McpRegistryFixtures.Refusal(() => registry.Replace(Asking("swap")));

        Assert.Equal(1, registry.Version);
        Assert.Equal(McpAccessKind.Authenticated, registry.Snapshot().Added["swap"].Security!.Access.Kind);
    }

    [Theory(DisplayName = "[SEC][UC-047] with an IAuthorizer registered (singleton or scoped) a Permission entry is "
                          + "registered; Public and Authenticated entries need none")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void The_check_follows_the_registered_service(bool authorizer, bool scoped)
    {
        using var provider = Provider(authorizer, scoped);
        var registry = provider.GetRequiredService<IMcpToolRegistry>();

        registry.Add(McpGateRig.Entry("open", McpToolAccess.Public));
        registry.Add(McpGateRig.Entry("signed", McpToolAccess.Authenticated));
        if (authorizer) registry.Add(Asking("needs.perm"));

        Assert.Equal(authorizer ? 3 : 2, registry.Version);
    }

    [Fact(DisplayName = "[SEC][UC-047] the check reads only the entries that ask a permission: a removal, a spec "
                        + "that replaces a generated tool and a missing change are judged as before")]
    public void The_check_leaves_the_other_changes_alone()
    {
        var registry = new InMemoryMcpToolRegistry(() => McpRegistryFixtures.Base, () => false);

        registry.Remove("base.zeta");
        registry.Replace(McpRegistryFixtures.Replacement("base.alpha", "again"));
        var missing = McpRegistryFixtures.Refusal(() => registry.Apply([null!]));

        Assert.Contains("missing or unknown", missing.Message);
        Assert.Equal(2, registry.Version);
    }
}
