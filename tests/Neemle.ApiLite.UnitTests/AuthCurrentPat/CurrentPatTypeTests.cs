using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
[Trait("Review", "APIL-138 FULL 1")]
public sealed class CurrentPatTypeTests
{
    [Fact]
    public void Required_nested_host_token_is_compilable()
    {
        var source = McpSecurityHarness.DeclaredVariant("""
            public class PatEnvelope<T>
            {
                public sealed class Token
                {
                }
            }

            public class NestedPatTools
            {
                [Authorize]
                [McpAccess(
                    McpAccessClass.Unscoped,
                    Reason = "fixture")]
                [McpTool(
                    "pat.nested",
                    Description = "d",
                    Mask = "m",
                    View = typeof(ThingView),
                    Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Run(
                    [CurrentPat] PatEnvelope<int>.Token token)
                    => Act.Run();
            }
            """);

        var built = McpSecurityHarness.Compile(
            source,
            loaded: true);

        Assert.DoesNotContain(
            built.Diagnostics,
            d => d.Severity == DiagnosticSeverity.Error);

        Assert.NotNull(built.Registration);
    }
}
