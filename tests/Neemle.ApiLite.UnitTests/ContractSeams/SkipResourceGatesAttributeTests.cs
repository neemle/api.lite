// APIL-191 (T6b) AC1, the neutral spelling alone: the runtime attribute carries SkipResourceGates and the generator reads
// it from the real attribute. These rows stay valid after APIL-184 removes SkipTenantResolution; they are NOT deleted there.
using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SkipResourceGatesAttributeTests
{
    [ApiController("p", Versioned = true, SkipResourceGates = true)]
    private sealed class Skipping;

    [ApiController]
    private sealed class Bare;

    [Fact(DisplayName = "[APIL-191] the runtime ApiControllerAttribute has a public bool SkipResourceGates that defaults "
                        + "to false and is read back as set by a named argument")]
    public void The_attribute_carries_the_flag()
    {
        var property = typeof(ApiControllerAttribute).GetProperty(nameof(ApiControllerAttribute.SkipResourceGates));

        Assert.NotNull(property);
        Assert.Equal(typeof(bool), property.PropertyType);
        Assert.True(property.CanRead && property.CanWrite);
        Assert.False(new ApiControllerAttribute().SkipResourceGates);
        Assert.True(typeof(Skipping).GetCustomAttribute<ApiControllerAttribute>()!.SkipResourceGates);
        Assert.False(typeof(Bare).GetCustomAttribute<ApiControllerAttribute>()!.SkipResourceGates);
        Assert.Equal("p", typeof(Skipping).GetCustomAttribute<ApiControllerAttribute>()!.Prefix);
        Assert.True(typeof(Skipping).GetCustomAttribute<ApiControllerAttribute>()!.Versioned);
    }

    private const string Source = """
        using Neemle.ApiLite;
        [ApiController(SkipResourceGates = true)] public sealed class Neutral { public void A() { } }
        [ApiController(SkipResourceGates = false)] public sealed class Off { public void A() { } }
        [ApiController] public sealed class Bare { public void A() { } }
        """;

    [Fact(DisplayName = "[APIL-191] a controller written with the real runtime attribute compiles with SkipResourceGates "
                        + "and the generator reads the flag from it")]
    public void The_generator_reads_the_flag_from_the_runtime_attribute()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SkipNeutral" + Guid.NewGuid().ToString("N"), Source, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);

        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        bool Skips(string type) => ActionSecurity.Of(
            compilation.GetTypeByMetadataName(type)!.GetMembers("A").OfType<IMethodSymbol>().Single(),
            ModelDeclarations.Empty).SkipResourceGates;
        Assert.True(Skips("Neutral"));
        Assert.False(Skips("Off"));
        Assert.False(Skips("Bare"));
    }
}
