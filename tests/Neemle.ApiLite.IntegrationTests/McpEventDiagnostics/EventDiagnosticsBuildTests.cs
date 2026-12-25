using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class EventDiagnosticsBuildTests
{
    private const string Valid = """
        using Neemle.ApiLite;

        namespace EvBuild;

        [McpToolHost]
        public partial class Host : McpHost;

        public sealed record Filter(string Region);

        [McpEvent("orders.created", Arguments = typeof(Filter))]
        [Authorize]
        public sealed record OrderCreated(string OrderId);

        [McpEvent("alert.raised")]
        [RequirePermission("alerts.read")]
        public sealed record AlertRaised(string Text);
        """;

    [Fact(DisplayName = "[UC-045] [APIL-166 AC7] valid declarations build with none of the three reports, and the "
                        + "generated host compiles")]
    public void A_valid_host_builds()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("EventBuild", Valid, references), new RegistrationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Id.StartsWith("APILITE", StringComparison.Ordinal));
        Assert.NotNull(GeneratorCompileHarness.EmitAndLoad(run));
    }
}
