using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SignalOriginTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static string[] Members(Type type) =>
    [
        .. type.GetMembers(Declared)
            .Select(x => x is MethodInfo method
                ? $"{method.ReturnType.Name} {method.Name}({Parameters(method)})"
                : $"{x.MemberType} {x.Name}")
            .Order(StringComparer.Ordinal),
    ];

    private static string Parameters(MethodInfo method) =>
        string.Join(", ", method.GetParameters().Select(x => x.ParameterType.Name));

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC5] the origin id is the 16 bytes the injected random source gave, "
                        + "and another source gives another id")]
    public void The_origin_id_comes_from_the_injected_source()
    {
        var first = new FixedRandomSource(1);
        var second = new FixedRandomSource(101);

        var signal = new InMemoryMcpChangeSignal(null, first);
        var one = signal.InstanceId;
        var other = new InMemoryMcpChangeSignal(null, second).InstanceId;

        Assert.Equal(16, one.ToByteArray().Length);
        Assert.Equal(first.Bytes, one.ToByteArray());
        Assert.Equal(second.Bytes, other.ToByteArray());
        Assert.Equal(one, signal.InstanceId);
        Assert.Equal([16], first.Asked);
        Assert.NotEqual(one, other);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC3] with no distributor, subscribing and publishing draw no random "
                        + "bytes, so a host without a cryptography library keeps running")]
    public void Without_distribution_no_random_bytes_are_drawn()
    {
        var source = new FixedRandomSource(1);
        var signal = new InMemoryMcpChangeSignal(null, source);

        using var subscription = signal.Subscribe(_ => { });
        signal.Publish(McpSignalKind.ToolsChanged);

        Assert.Empty(source.Asked);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100 AC5] an instance built without a source, and the one AddApiLite registers, "
                        + "have an origin id")]
    public void The_default_source_is_used()
    {
        using var registered = new DistributionInstance();

        Assert.NotEqual(Guid.Empty, new InMemoryMcpChangeSignal().InstanceId);
        Assert.NotEqual(Guid.Empty, registered.Signal.InstanceId);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC5] the port and the receiver carry a kind and an origin id and "
                        + "nothing else")]
    public void The_public_members_are_the_expected_set()
    {
        Assert.Equal(["Void PublishRemote(McpSignalKind, Guid)"], Members(typeof(IMcpSignalDistributor)));
        Assert.Equal(["Void Receive(McpSignalKind, Guid)"], Members(typeof(McpSignalReceiver)));
        Assert.Empty(typeof(McpSignalReceiver).GetInterfaces());
        Assert.True(typeof(McpSignalReceiver).IsSealed);
    }
}
