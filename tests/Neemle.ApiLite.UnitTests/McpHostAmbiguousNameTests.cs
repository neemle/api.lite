using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): a host whose name another type of the compilation shares is still found by its name
// (the compilation resolves a source type before any other): the generators run without a failure and say nothing about
// it (the compiler reports the two types).
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHostAmbiguousNameTests
{
    [Fact(DisplayName = "a host that another type of the compilation shares its name with is found: no generator fails "
                        + "and none reports it")]
    public void An_ambiguous_host_is_found()
    {
        var built = Compile(
            DeclaredVariant("public class SecMcp { }"),
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "another type shares the host's name",
                "CS0260 Missing partial modifier on declaration of type 'SecMcp'"));

        Assert.DoesNotContain(built.Diagnostics, d => d.Id.StartsWith("APILITE", StringComparison.Ordinal));
        Assert.DoesNotContain(built.Diagnostics, d => d.Id == "CS8785");
        Assert.Equal("", built.Tools);
        Assert.Equal("", built.RegistrationText);
    }
}
