using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedCancellationFixtures;

namespace Neemle.ApiLite.Tests;

// APIL-170 (APIL-74 B4g), finding F1: only an OVERRIDE of one of the two Dispatch overloads of McpHost makes the
// generator keep out of the way. A method that is not an override (private, new) with exactly the six or the seven
// parameter types must not silence it: the generator still writes its seven-parameter override, and the compiler says
// so loudly (CS0111 for a duplicate) instead of the host's tools being answered by McpHost's default with no diagnostic.
// T1 and T2 (McpCancellationGeneratedToolTests) stay the rows for the true overrides.
[Trait("Layer", "Unit")]
[Collection(CancellationProbe.CollectionName)]
public sealed class McpCancellationNonOverrideDispatchTests
{
    private const string Seven =
        "global::System.Threading.Tasks.Task<string>?Dispatch(stringname,global::System.IServiceProviderservices,";

    private const string NonOverrideSix = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
            private new Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) => null;
        }

        """;

    private const string NonOverrideSeven = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
            private new Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
                CancellationToken cancellationToken) => null;
        }

        """;

    [Theory(DisplayName = "[SEC][UC-043] [APIL-170] F1 a Dispatch that is not an override of McpHost's does not stop "
                          + "the generator: the seven-parameter override is still emitted")]
    [InlineData(NonOverrideSix)]
    [InlineData(NonOverrideSeven)]
    public void A_non_override_dispatch_does_not_suppress_the_generated_override(string host)
    {
        var text = Compact(Generate(Fixture(host)).Text(RegistrationGenerator.McpHint));

        Assert.Contains("protectedoverride" + Seven, text, StringComparison.Ordinal);
        Assert.Contains(
            "=>GeneratedToolWithToken(name,services,caller,id,userId,arguments,cancellationToken);", text,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] F1 a non-override Dispatch with the seven parameter types is a loud "
                        + "CS0111, not a silent host without tools")]
    public void A_non_override_seven_parameter_dispatch_is_refused_by_the_compiler()
    {
        var run = Generate(Fixture(NonOverrideSeven));

        Assert.Contains(run.Output.GetDiagnostics(), d => d.Id == "CS0111" && d.Severity == DiagnosticSeverity.Error);
    }

    // The six-parameter method that does not override is no duplicate of anything the generator writes (the generator
    // writes the seven-parameter one), so the compiler has nothing to refuse: the host compiles, its method is never
    // called, and the generated override serves the tools. What matters is that the tools are served, not bypassed.
    [Fact(DisplayName = "[SEC][UC-043] [APIL-170] F1 a non-override Dispatch with the six parameter types compiles and "
                        + "is not a bypass: the generated override serves the tools with the request token")]
    public async Task A_non_override_six_parameter_dispatch_does_not_bypass_the_generated_tools()
    {
        CancellationProbe.Reset();
        var built = Build(Fixture(NonOverrideSix));
        using var aborted = new CancellationTokenSource();

        var answer = await CallAsync(HostOf(built), "thing.get", """{"id":"x"}""", ServicesOf(aborted.Token));

        Assert.Equal("row:x", Text(answer));
        Assert.Equal(aborted.Token, CancellationProbe.Seen);
    }
}
