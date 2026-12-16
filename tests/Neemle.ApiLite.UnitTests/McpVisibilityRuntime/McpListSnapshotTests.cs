using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpListSnapshotTests
{
    private static Action<IServiceCollection> Services(IAuthorizer authorizer) => services => services
        .AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
        .AddSingleton(authorizer);

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5 AC9] over HTTP a registry entry that is removed WHILE the list is "
                        + "built is still in the list, so the scope is private: the scope comes from the snapshot "
                        + "the list was built from, not from a second read")]
    public async Task The_scope_is_taken_from_the_list_own_snapshot()
    {
        IMcpToolRegistry? registry = null;
        var authorizer = new StubAuthorizer((_, _) =>
        {
            registry!.Remove(RuntimeEntries.Guarded);
            return Task.FromResult(true);
        });
        await using var rig = await RuntimeRig.StartAsync(Registration([], Rows()), Services(authorizer));
        registry = rig.Registry;
        registry.Add(RuntimeEntries.With(RuntimeEntries.Guarded, McpToolAccess.Permission(Needed)));

        var reply = await rig.ListAsync(modern: true, Granted);

        Assert.Equal([RuntimeEntries.Guarded], reply.Names());
        Assert.Equal("private", reply.Scope());
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC5 AC9] a modern tools/list reads the host catalogue, the access "
                          + "rows and the registry once: ONE host instance is created for the request, the list and "
                          + "its scope come from it")]
    [InlineData("tools/list")]
    [InlineData("server/discover")]
    public async Task One_host_instance_serves_the_request(string method)
    {
        var created = 0;
        var registration = new ApiLiteMcpHostRegistration(
            "apil164.count", nameof(VisibilityHost), _ =>
            {
                Interlocked.Increment(ref created);
                return VisibilityHost.Standard();
            });
        await using var rig = await RuntimeRig.StartAsync(registration, Services(StubAuthorizer.Granting));

        var reply = await rig.ModernAsync(method, Granted);

        Assert.Equal(200, reply.Status);
        Assert.Equal(1, created);
    }
}
