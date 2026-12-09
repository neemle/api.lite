using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpRandomSourceTests
{
    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC2 the default source fills 16 bytes and two reads differ in at "
        + "least one byte")]
    public void The_default_source_fills_and_two_reads_differ()
    {
        var first = new byte[16];
        var second = new byte[16];

        McpRandomSource.Default.Fill(first);
        McpRandomSource.Default.Fill(second);

        Assert.NotEqual(first, second);
        Assert.Contains(first, b => b != 0);
    }

    [Fact(DisplayName = "[APIL-176] AC2 the default source fills exactly the span it is given and the default is "
        + "one instance")]
    public void The_default_source_stays_inside_the_span()
    {
        var buffer = new byte[32];

        McpRandomSource.Default.Fill(buffer.AsSpan(0, 16));

        Assert.All(buffer.Skip(16), b => Assert.Equal(0, b));
        Assert.Same(McpRandomSource.Default, McpRandomSource.Default);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC2 the random source is an internal seam with no public member, "
        + "and a private default")]
    public void The_source_type_has_no_public_member()
    {
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.DeclaredOnly;

        Assert.True(typeof(McpRandomSource).IsNotPublic);
        Assert.Empty(typeof(McpRandomSource).GetMembers(Public));
        Assert.True(McpRandomSource.Default.GetType().IsNestedPrivate);
    }
}
