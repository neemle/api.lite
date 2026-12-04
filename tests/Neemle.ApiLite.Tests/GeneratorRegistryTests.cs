using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The pre-compile runner runs the generators the package ships, and it carries its own list of them: a generator that
// is not in that list runs in the compiler and not in the runner, so a pre-compile build would lack its output. The set
// of [Generator] classes of Neemle.ApiLite.Generator must be the set Runner.DefaultGenerators builds. The stand-down
// half is in PreCompileStandDownTests (APIL-44).
[Trait("Layer", "Unit")]
public sealed class GeneratorRegistryTests
{
    private const string GeneratorAttribute = "Microsoft.CodeAnalysis.GeneratorAttribute";

    private static string[] Declared() =>
    [
        .. typeof(SeenMembersGenerator).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == GeneratorAttribute))
            .Select(t => t.FullName!)
            .Order(StringComparer.Ordinal),
    ];

    // The runner assembly is a ProjectReference of this project, so the build of this project builds it first and the
    // list below is the one of the source in this tree: it cannot be a stale dll found by walking the file system. The
    // reference is checked, so a project that loses it fails here by name and not by an empty or older list.
    private static string[] Registered()
    {
        var runner = typeof(Neemle.ApiLite.Runner.Runner).Assembly;
        var beside = Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runner.dll");
        Assert.True(File.Exists(runner.Location) && File.Exists(beside),
            "the runner assembly is not beside the test assembly, where the project reference puts it: " + beside);
        var generators = Neemle.ApiLite.Runner.Runner.DefaultGenerators();
        return [.. generators.Select(g => g.GetGeneratorType().FullName!).Order(StringComparer.Ordinal)];
    }

    [Fact(DisplayName = "the runner's default generators are the [Generator] classes of the generator assembly")]
    public void Runner_default_generators_equal_the_declared_generators()
    {
        var declared = Declared();

        // Guards against a vacuous pass: an empty set on both sides would be equal.
        Assert.Contains("Neemle.ApiLite.Generator.SeenMembersGenerator", declared);
        Assert.Contains("Neemle.ApiLite.Generator.JsonCodecGenerator", declared);
        Assert.True(declared.Length >= 7, string.Join(", ", declared));

        Assert.Equal(declared, Registered());
    }
}
