using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class GateAssertions
{
    internal const string Root = "22222222-2222-2222-2222-222222222222";
    internal const string Child = "33333333-3333-3333-3333-333333333333";
    internal const string Parent = "44444444-4444-4444-4444-444444444444";
    internal const string Item = "55555555-5555-5555-5555-555555555555";

    internal static readonly IReadOnlyDictionary<string, Action<IGateRig>> All =
        new Dictionary<string, Action<IGateRig>>(StringComparer.Ordinal)
        {
            ["a root route asks the Reach of its model, stamps its id and runs"] = DefaultReach,
            ["a refused Reach answers Forbidden, stamps nothing and never reaches the stage"] = ReachRefused,
            ["a declared gate is the only question asked of its model"] = GateSubstitutes,
            ["a refused gate answers Forbidden and nothing after it is asked"] = GateRefused,
            ["a child model asks its Reach, then its ParentOf, and stamps both ids before the stage"] = ParentStamp,
            ["a gate of a child model still reads and stamps the parent"] = GateReadsParent,
            ["a ParentOf that finds no parent refuses and never runs the action"] = MissingParent,
            ["a refused child Reach never reads its parent"] = RefusedChildReadsNoParent,
            ["a permission on a root route goes to the Permission of the root model, after the stage"] = RootPermission,
            ["a permission on a child route goes to the root model with the id ParentOf answered"] = ChildPermission,
            ["a denied permission files the declared audit row by parameter name, then refuses"] = DeniedIsAudited,
            ["a granted permission files no audit row and asks the plain authorizer nothing"] = GrantedIsNotAudited,
            ["a route that names no model asks the host nothing and stamps nothing"] = PlainAsksNothing,
            ["a stage that refuses ends the call before the permission is asked"] = StageRefusal,
            ["an anonymous call is answered before any question of the host"] = AuthenticationFirst,
            ["a private route naming a model that asks no question runs after authentication (owner decision C1)"] =
                NoQuestionRuns,
            ["a permission on a model that declares none asks the plain authorizer, and a refusal never runs"] =
                NoQuestionPermission,
        };

    private static string Stage(string root = "", string child = "") => "stage:" + root + ":" + child;

    private static void Refused(GateReply reply)
    {
        Assert.Equal("forbidden", reply.Kind);
        Assert.False(reply.Ran);
        Assert.DoesNotContain("tenant", reply.Raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("workspace", reply.Raw, StringComparison.OrdinalIgnoreCase);
    }

    private static void DefaultReach(IGateRig rig)
    {
        var reply = rig.Call("root", Root);

        Assert.Equal("ok", reply.Kind);
        Assert.True(reply.Ran);
        Assert.Equal([$"reach:root:{Root}", Stage(Root)], rig.Calls);
        Assert.Equal(Root + ":", reply.Facts);
    }

    private static void ReachRefused(IGateRig rig)
    {
        rig.Set("Granted", false);

        var reply = rig.Call("root", Root);

        Refused(reply);
        Assert.Equal([$"reach:root:{Root}"], rig.Calls);
        Assert.Equal(":", reply.Facts);
    }

    private static void GateSubstitutes(IGateRig rig)
    {
        var reply = rig.Call("rootgate", Root);

        Assert.True(reply.Allowed);
        Assert.Equal([$"gate:root:{Root}", Stage(Root)], rig.Calls);
    }

    private static void GateRefused(IGateRig rig)
    {
        rig.Set("Granted", false);

        Refused(rig.Call("rootgate", Root));

        Assert.Equal([$"gate:root:{Root}"], rig.Calls);
    }

    private static void ParentStamp(IGateRig rig)
    {
        rig.Set("Parent", Guid.Parse(Parent));

        var reply = rig.Call("child", Child);

        Assert.True(reply.Ran);
        Assert.Equal([$"reach:child:{Child}", $"parentof:child:{Child}", Stage(Parent, Child)], rig.Calls);
        Assert.Equal(Parent + ":" + Child, reply.Facts);
    }

    private static void GateReadsParent(IGateRig rig)
    {
        rig.Set("Parent", Guid.Parse(Parent));

        var reply = rig.Call("childgate", Child);

        Assert.True(reply.Allowed);
        Assert.Equal([$"gate:child:{Child}", $"parentof:child:{Child}", Stage(Parent, Child)], rig.Calls);
    }

    private static void MissingParent(IGateRig rig)
    {
        Refused(rig.Call("child", Child));

        Assert.Equal([$"reach:child:{Child}", $"parentof:child:{Child}"], rig.Calls);
    }

    private static void RefusedChildReadsNoParent(IGateRig rig)
    {
        rig.Set("Granted", false);
        rig.Set("Parent", Guid.Parse(Parent));

        Refused(rig.Call("childgate", Child));

        Assert.Equal([$"gate:child:{Child}"], rig.Calls);
    }

    private static void RootPermission(IGateRig rig)
    {
        var reply = rig.Call("rootperm", Root, Item);

        Assert.True(reply.Allowed);
        Assert.Equal([$"reach:root:{Root}", Stage(Root), $"perm:root:{Root}:p.read"], rig.Calls);
    }

    private static void ChildPermission(IGateRig rig)
    {
        rig.Set("Parent", Guid.Parse(Parent));

        var reply = rig.Call("childperm", Child);

        Assert.True(reply.Allowed);
        Assert.Equal(
            [$"reach:child:{Child}", $"parentof:child:{Child}", Stage(Parent, Child), $"perm:root:{Parent}:p.read"],
            rig.Calls);
    }

    private static void DeniedIsAudited(IGateRig rig)
    {
        rig.Set("Permitted", false);

        var reply = rig.Call("rootperm", Root, Item);

        Refused(reply);
        Assert.Equal([$"reach:root:{Root}", Stage(Root), $"perm:root:{Root}:p.read"], rig.Calls);
        Assert.Equal([$"{HostSource.Caller}|item|{Item}|read|{Root}"], rig.Audit);
    }

    private static void GrantedIsNotAudited(IGateRig rig)
    {
        rig.Call("rootperm", Root, Item);

        Assert.Empty(rig.Audit);
        Assert.DoesNotContain(rig.Calls, call => call.StartsWith("authorizer:", StringComparison.Ordinal));
    }

    private static void PlainAsksNothing(IGateRig rig)
    {
        var reply = rig.Call("plain");

        Assert.True(reply.Ran);
        Assert.Equal([Stage()], rig.Calls);
        Assert.Equal(":", reply.Facts);
    }

    private static void StageRefusal(IGateRig rig)
    {
        rig.Set("StageAdmits", false);

        var reply = rig.Call("rootperm", Root, Item);

        Refused(reply);
        Assert.Equal([$"reach:root:{Root}", Stage(Root)], rig.Calls);
        Assert.Empty(rig.Audit);
    }

    private static void AuthenticationFirst(IGateRig rig)
    {
        var reply = rig.Call("root", Root, anonymous: true);

        Assert.False(reply.Allowed);
        Assert.False(reply.Ran);
        Assert.Equal(rig.Surface == "REST" ? "unauthorized" : "forbidden", reply.Kind);
        Assert.Empty(rig.Calls);
    }

    private static void NoQuestionRuns(IGateRig rig)
    {
        var reply = rig.Call("note", Root);

        Assert.True(reply.Allowed);
        Assert.True(reply.Ran);
        Assert.Equal([Stage()], rig.Calls);
    }

    private static void NoQuestionPermission(IGateRig rig)
    {
        var granted = rig.Call("noteperm", Root);
        rig.Calls.Clear();
        rig.Set("Permitted", false);

        var refused = rig.Call("noteperm", Root);

        Assert.True(granted.Ran);
        Refused(refused);
        Assert.Equal([Stage(), "authorizer:p.read"], rig.Calls);
    }
}
