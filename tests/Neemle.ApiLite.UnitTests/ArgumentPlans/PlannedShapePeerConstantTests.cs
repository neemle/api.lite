using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: the body graph names a tool's shapes without reading [ApiParam], whose constants another generator may
// supply. SeenMembersGenerator is given the compilation before that generator has written them.
[Trait("Layer", "Unit")]
public sealed class PlannedShapePeerConstantTests
{
    private const string Peer = """
        namespace Wire
        {
            public static class PeerTexts { public const string A = "a"; }
            public sealed partial record Pick { public string? Secret { get; set; } }
        }
        """;

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            public sealed record Row(int A);

            public sealed record Line(string Label);

            public sealed partial record Pick(
                string Name, [property: ApiParam("t", Values = new[] { PeerTexts.A })] string? Tag);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<Row>> Make(
                    Pick pick,
                    [ApiParam("k", Values = new[] { PeerTexts.A })] string kind,
                    [ApiParam("l", Values = new[] { PeerTexts.A })] IReadOnlyList<Line> lines) =>
                    throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "[APIL-221] AC3 an [ApiParam] constant a peer generator supplies costs a tool library neither "
        + "its manifest nor APILITE031")]
    public void The_manifest_is_written_and_the_peer_member_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PeerConstant", Source, McpGoldenReferences.All(),
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "PeerTexts is written by the peer generator the run adds",
                "CS0103 The name 'PeerTexts' does not exist"));

        var outcome = GeneratorCompileHarness.Run(
            compilation, new SeenMembersGenerator(), new PeerTestDoubles.TextGenerator(Peer));

        Assert.All(outcome.Result.Results, x => Assert.Null(x.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains(
            outcome.Output.SyntaxTrees,
            x => x.FilePath.EndsWith(SeenMembersGenerator.HintName, StringComparison.Ordinal));
        var added = Assert.Single(PeerTestDoubles.Analyze(outcome.Output, new PeerAddedMemberAnalyzer()));
        Assert.Equal("APILITE031", added.Id);
    }
}
