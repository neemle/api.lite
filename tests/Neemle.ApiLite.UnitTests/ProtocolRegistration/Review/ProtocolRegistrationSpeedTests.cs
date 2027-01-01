using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolRegistrationRun;

namespace Neemle.ApiLite.Tests;

[Trait("Review", "APIL-275 FULL 1")]
public sealed class ProtocolRegistrationSpeedTests
{
    [Fact]
    public void Reading_marked_actions_scales_with_the_number_of_actions()
    {
        var small = Actions(64);
        var large = Actions(256);

        _ = ProtocolRegistrationEmit.Read(small[0], ModelDeclarations.Empty);
        _ = ProtocolRegistrationEmit.Read(large[0], ModelDeclarations.Empty);

        var smallBytes = AllocatedByReads(small);
        var largeBytes = AllocatedByReads(large);

        Assert.True(
            largeBytes <= smallBytes * 8,
            $"Four times as many actions allocated {largeBytes} bytes versus {smallBytes} bytes.");
    }

    private static IMethodSymbol[] Actions(int count)
    {
        var methods = string.Join(
            "\n",
            Enumerable.Range(0, count).Select(i =>
                $"[Grpc] [Get(\"{i}\")] public Task<IResult> M{i}() => null!;"));
        var compilation = Compile(
            $"[ApiController(\"items\")] public sealed class ItemsController {{ {methods} }}");

        return compilation.GetTypeByMetadataName("ItemsController")!
            .GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.Name.StartsWith("M", StringComparison.Ordinal))
            .ToArray();
    }

    private static long AllocatedByReads(IMethodSymbol[] actions)
    {
        var found = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();

        foreach (var action in actions)
            if (ProtocolRegistrationEmit.Read(action, ModelDeclarations.Empty) is not null)
                found++;

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(actions.Length, found);
        return allocated;
    }
}
