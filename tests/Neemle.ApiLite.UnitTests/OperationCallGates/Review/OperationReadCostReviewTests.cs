using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-238 FULL 1")]
public sealed class OperationReadCostReviewTests
{
    private const int Count = 64;

    [Fact(DisplayName = "Grouping marked actions does not multiply generator allocations")]
    public void Marked_actions_share_controller_reading()
    {
        var grouped = Input(true);
        var distributed = Input(false);

        Measure(grouped);
        Measure(distributed);

        var distributedBytes = Enumerable.Range(0, 3)
            .Select(_ => Measure(distributed))
            .Min();

        var groupedBytes = Enumerable.Range(0, 3)
            .Select(_ => Measure(grouped))
            .Min();

        Assert.True(
            groupedBytes <= distributedBytes * 2,
            $"Grouped allocated {groupedBytes:N0} bytes, " +
            $"distributed allocated {distributedBytes:N0} bytes.");
    }

    private static long Measure(CSharpCompilation compilation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        var run = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None, new ProtocolGenerator());

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        EndpointRuntimeHarness.AssertNoErrors(
            "generator", run.Diagnostics);

        Assert.Equal(Count, OperationCallFixture.Files(run).Length);

        return bytes;
    }

    private static CSharpCompilation Input(bool grouped)
    {
        var source = new StringBuilder("""
            using System.Threading.Tasks;
            using Neemle.ApiLite;

            namespace Shop
            {
                [Authorize]
                [ApiController("bulk")]
                public sealed class BulkController
                {
            """);

        for (var i = 0; i < Count; i++)
            source.AppendLine(Action(i, grouped));

        source.AppendLine("}");

        for (var i = 0; i < Count; i++)
        {
            source.AppendLine(
                $"[Authorize] [ApiController(\"single{i}\")]");

            source.AppendLine(
                $"public sealed class Single{i}Controller {{");

            source.AppendLine(Action(i, !grouped));
            source.AppendLine("}");
        }

        source.AppendLine("}");

        var run = OperationCallFixture.Generate(
            source.ToString(),
            BuildProperties.None,
            new ProtocolGenerator());

        EndpointRuntimeHarness.AssertNoErrors(
            "generator", run.Diagnostics);

        return (CSharpCompilation)run.Output.RemoveSyntaxTrees(
            run.Result.GeneratedTrees);
    }

    private static string Action(int index, bool marked)
    {
        var marker = marked ? "[Grpc]" : "";

        return $"{marker} [Get(\"item{index}\")] " +
            $"public Task<Outcome<int>> Read{index}() => " +
            "Task.FromResult(Outcome<int>.Ok(1));";
    }
}
