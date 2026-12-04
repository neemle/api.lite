using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The pre-compile runner runs the generators the package ships, and it carries its own list of them: a generator that
// is not in that list runs in the compiler and not in the runner, so a pre-compile build would lack its output. The set
// of [Generator] classes of Neemle.ApiLite.Generator must be the set Runner.DefaultGenerators builds. (APIL-44 extends
// this with the stand-down half.)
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

    // The runner project is not referenced by this project; the solution build puts its assembly beside its sources,
    // and the stage builds the solution before it runs a test.
    private static Assembly RunnerAssembly()
    {
        var found = new List<string>();
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var runner = Path.Combine(dir.FullName, "src", "Neemle.ApiLite.Runner", "bin");
            if (!Directory.Exists(runner)) continue;
            found.AddRange(Directory.GetFiles(runner, "Neemle.ApiLite.Runner.dll", SearchOption.AllDirectories));
            break;
        }
        var release = AppContext.BaseDirectory.Contains("Release", StringComparison.Ordinal);
        var configuration = release ? "Release" : "Debug";
        var path = Assert.Single(found, f => f.Contains(configuration, StringComparison.Ordinal));
        return Assembly.LoadFrom(path);
    }

    private static string[] Registered()
    {
        var runner = RunnerAssembly().GetType("Neemle.ApiLite.Runner.Runner")!;
        var build = runner.GetMethod("DefaultGenerators")!;
        var generators = (IReadOnlyList<ISourceGenerator>)build.Invoke(null, null)!;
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
