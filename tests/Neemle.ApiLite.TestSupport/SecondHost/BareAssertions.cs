using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class BareAssertions
{
    internal static readonly IReadOnlyDictionary<string, Action<IGateRig>> All =
        new Dictionary<string, Action<IGateRig>>(StringComparer.Ordinal)
        {
            ["a route that names an id token on a host with no model asks the host nothing and runs"] = Nothing,
            ["a permission on a host with no model is asked of the plain authorizer, user and permission"] = Plain,
            ["a refused permission on a host with no model answers Forbidden and never runs"] = Refused,
            ["an anonymous call on a host with no model is answered before the stage"] = Anonymous,
        };

    private static void Nothing(IGateRig rig)
    {
        var reply = rig.Call("root", GateAssertions.Root);

        Assert.True(reply.Allowed);
        Assert.True(reply.Ran);
        Assert.Equal(["stage::"], rig.Calls);
        Assert.Equal(":", reply.Facts);
    }

    private static void Plain(IGateRig rig)
    {
        var reply = rig.Call("perm", GateAssertions.Root);

        Assert.True(reply.Allowed);
        Assert.Equal(["stage::", "authorizer:p.read"], rig.Calls);
    }

    private static void Refused(IGateRig rig)
    {
        rig.Set("Permitted", false);

        var reply = rig.Call("perm", GateAssertions.Root);

        Assert.Equal("forbidden", reply.Kind);
        Assert.False(reply.Ran);
        Assert.Equal(["stage::", "authorizer:p.read"], rig.Calls);
    }

    private static void Anonymous(IGateRig rig)
    {
        var reply = rig.Call("root", GateAssertions.Root, anonymous: true);

        Assert.Equal(rig.Surface == "REST" ? "unauthorized" : "forbidden", reply.Kind);
        Assert.Empty(rig.Calls);
    }
}
