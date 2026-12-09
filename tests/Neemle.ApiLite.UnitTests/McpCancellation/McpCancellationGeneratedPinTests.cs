using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedCancellationFixtures;

namespace Neemle.ApiLite.Tests;

// APIL-89 AC5 (scope) left two rows pinning that a GENERATED [McpTool] action was not given the request token. APIL-170
// (B4g) is the generator half and rewrites exactly these two rows: the first is now a tool that receives the token and
// observes the abort of its request, the second is the generated host's seven-parameter override. The rest of the leaf
// is in McpCancellationGeneratedToolTests.
[Trait("Layer", "Unit")]
[Collection(CancellationProbe.CollectionName)]
public sealed class McpCancellationGeneratedPinTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] a generated [McpTool] action with a CancellationToken parameter "
                        + "receives a token that is cancelled when the request is aborted (real loopback host, "
                        + "controlled client abort)")]
    public async Task A_generated_action_with_a_token_parameter_receives_the_request_token()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(PlainHost));

        await AbortedWaitIsObservedAsync(HostOf(built));

        Assert.Equal(1, CancellationProbe.ActionCalls);
        Assert.True(CancellationProbe.Seen!.Value.IsCancellationRequested);
        Assert.True(CancellationProbe.Seen.Value.CanBeCanceled);
    }

    [Fact(DisplayName = "[APIL-170] a generated host overrides the seven-parameter Dispatch (and not the six-parameter "
                        + "one), and the token of its request is the very token its action is given")]
    public async Task A_generated_host_runs_through_the_seven_parameter_override()
    {
        CancellationProbe.Reset();
        var run = Generate(Fixture(PlainHost));
        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        var registration = Compact(run.Text(Generator.RegistrationGenerator.McpHint));
        using var aborted = new CancellationTokenSource();
        var host = HostOf(Build(Fixture(PlainHost)));

        var answer = await CallAsync(host, "thing.get", """{"id":"x"}""", ServicesOf(aborted.Token));

        Assert.Contains(
            "global::System.Threading.CancellationTokencancellationToken)=>GeneratedToolWithToken(name,services,caller,"
            + "id,userId,arguments,cancellationToken);",
            registration, StringComparison.Ordinal);
        Assert.DoesNotContain("arguments)=>GeneratedTool(", registration, StringComparison.Ordinal);
        Assert.Equal("row:x", Text(answer));
        Assert.Equal(1, CancellationProbe.ActionCalls);
        Assert.Equal(aborted.Token, CancellationProbe.Seen);
        Assert.False(CancellationProbe.Seen!.Value.IsCancellationRequested);
        aborted.Cancel();
        Assert.True(CancellationProbe.Seen.Value.IsCancellationRequested);
    }
}
