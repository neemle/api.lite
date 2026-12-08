using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): a host whose name two types of the compilation share is no host a compilation can
// resolve by name: the generators leave it alone, and say nothing about it (the compiler reports the two types).
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHostAmbiguousNameTests
{
    [Fact(DisplayName = "a host that another type of the compilation shares its name with generates no tools and no "
                        + "registration, and no diagnostic of the generators")]
    public void An_ambiguous_host_generates_nothing()
    {
        var built = Compile(Variant("public class SecMcp { }"));

        Assert.DoesNotContain(built.Diagnostics, d => d.Id.StartsWith("APILITE", StringComparison.Ordinal));
        Assert.DoesNotContain(built.Diagnostics, d => d.Id == "CS8785");
        Assert.Equal("", built.Tools);
        Assert.Equal("", built.RegistrationText);
    }
}
