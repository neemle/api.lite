using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (user permission 2026-12-07, "Так, обидва"): PeerTestDoubles.Analyze gave an analysis 60 s of wall time,
// which a host that other jobs share does not always leave (red in 2 of 3 integration runs at load 50-100 on 8
// CPUs). The deadline stays, so a walk that does not end still fails its test, but as a backstop far above what a
// loaded host makes of an analysis that ends (ten minutes), and a test can give a shorter one. What the tests that
// call it prove is unchanged.
[Trait("Layer", "Unit")]
public sealed class PeerAnalyzeDeadlineTests
{
    private static readonly CSharpCompilation Empty = GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
        "Empty", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));

    [Fact(DisplayName = "the deadline of an analysis is a backstop of minutes, not a minute")]
    public void The_backstop_is_far_above_what_a_loaded_host_needs() =>
        Assert.True(
            PeerTestDoubles.AnalyzeBackstop >= TimeSpan.FromMinutes(5), PeerTestDoubles.AnalyzeBackstop.ToString());

    [Fact(DisplayName = "an analysis that does not end within its deadline fails with a cancellation")]
    public void A_walk_that_does_not_end_fails_at_its_deadline() =>
        Assert.ThrowsAny<OperationCanceledException>(() => PeerTestDoubles.Analyze(
            Empty, false, TimeSpan.FromSeconds(2), new WaitingAnalyzer(TimeSpan.FromSeconds(30))));

    [Fact(DisplayName = "an analysis that ends within its deadline returns what the analyzers reported")]
    public void A_walk_that_ends_returns_its_diagnostics() =>
        Assert.Empty(PeerTestDoubles.Analyze(
            Empty, false, TimeSpan.FromMinutes(5), new WaitingAnalyzer(TimeSpan.Zero)));

    [Fact(DisplayName = "the analysis a test asks for by default runs under the backstop")]
    public void The_default_analysis_returns_its_diagnostics() =>
        Assert.Empty(PeerTestDoubles.Analyze(Empty, new WaitingAnalyzer(TimeSpan.Zero)));
}
