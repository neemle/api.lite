using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class KeyedAssertions
{
    internal const string Key = "Acme_7:x y";

    internal static readonly IReadOnlyDictionary<string, Action<IGateRig>> All =
        new Dictionary<string, Action<IGateRig>>(StringComparer.Ordinal)
        {
            ["a string-id model is asked with its text unchanged and stamps its parent and itself"] = TextId,
            ["a refused Reach of a string-id model never reads its parent"] = Refused,
            ["a string-id model whose ParentOf finds no parent refuses"] = MissingParent,
            ["a permission on a string-id route goes to the root with the id ParentOf answered, and its denial is "
                + "audited"] = PermissionDenied,
        };

    private static string Stage(string root, string key) => "stage:" + root + "::" + key;

    private static void TextId(IGateRig rig)
    {
        rig.Set("Parent", Guid.Parse(GateAssertions.Parent));

        var reply = rig.Call("keyed", Key);

        Assert.True(reply.Ran);
        Assert.Equal(
            [$"reach:key:{Key}", $"parentof:key:{Key}", Stage(GateAssertions.Parent, Key)], rig.Calls);
        Assert.Equal(GateAssertions.Parent + "::" + Key, reply.Facts);
    }

    private static void Refused(IGateRig rig)
    {
        rig.Set("Granted", false);
        rig.Set("Parent", Guid.Parse(GateAssertions.Parent));

        var reply = rig.Call("keyed", Key);

        Assert.Equal("forbidden", reply.Kind);
        Assert.Equal([$"reach:key:{Key}"], rig.Calls);
    }

    private static void MissingParent(IGateRig rig)
    {
        var reply = rig.Call("keyed", Key);

        Assert.Equal("forbidden", reply.Kind);
        Assert.False(reply.Ran);
        Assert.Equal([$"reach:key:{Key}", $"parentof:key:{Key}"], rig.Calls);
    }

    private static void PermissionDenied(IGateRig rig)
    {
        rig.Set("Parent", Guid.Parse(GateAssertions.Parent));
        rig.Set("Permitted", false);

        var reply = rig.Call("keyperm", Key, GateAssertions.Item);

        Assert.Equal("forbidden", reply.Kind);
        Assert.Equal(
            [
                $"reach:key:{Key}", $"parentof:key:{Key}", Stage(GateAssertions.Parent, Key),
                $"perm:root:{GateAssertions.Parent}:p.read",
            ],
            rig.Calls);
        Assert.Equal([$"{HostSource.Caller}|item|{GateAssertions.Item}|read|{GateAssertions.Parent}"], rig.Audit);
    }
}
