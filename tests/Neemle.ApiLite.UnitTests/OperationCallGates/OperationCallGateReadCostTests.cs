using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateReadCostTests
{
    private const int Count = 64;

    [Fact(DisplayName = "Marked actions of one controller cost what the same actions of many controllers cost")]
    public void A_marked_action_reads_its_own_verbs_only()
    {
        var grouped = Input(true);
        var spread = Input(false);
        Allocated(grouped);
        Allocated(spread);

        var spreadBytes = Enumerable.Range(0, 3).Min(_ => Allocated(spread));
        var groupedBytes = Enumerable.Range(0, 3).Min(_ => Allocated(grouped));

        Assert.InRange(groupedBytes, 0, spreadBytes + (spreadBytes / 20));
    }

    private static long Allocated(CSharpCompilation compilation)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var run = GeneratorCompileHarness.Run(compilation, BuildProperties.None, new ProtocolGenerator());
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(Count, Files(run).Length);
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
        for (var i = 0; i < Count; i++) source.AppendLine(Action(i, grouped));
        source.AppendLine("}");
        for (var i = 0; i < Count; i++)
        {
            source.AppendLine($"[Authorize] [ApiController(\"single{i}\")] public sealed class Single{i}Controller {{");
            source.AppendLine(Action(i, !grouped)).AppendLine("}");
        }

        source.AppendLine("}");
        var run = Generate(source.ToString(), BuildProperties.None, new ProtocolGenerator());
        return (CSharpCompilation)run.Output.RemoveSyntaxTrees(run.Result.GeneratedTrees);
    }

    private static string Action(int index, bool marked) =>
        (marked ? "[Grpc] " : "") + $"[Get(\"item{index}\")] public Task<Outcome<int>> Read{index}() => "
        + "Task.FromResult(Outcome<int>.Ok(1));";
}
