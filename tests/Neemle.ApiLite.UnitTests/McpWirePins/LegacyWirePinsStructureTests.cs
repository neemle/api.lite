using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class LegacyWirePinsStructureTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly string[] ClaimTrees =
    [
        "tests/Neemle.ApiLite.UnitTests/McpWirePins",
        "tests/Neemle.ApiLite.IntegrationTests/McpWirePins",
    ];

    private static readonly string[] Forbidden =
    [
        @"\bclass\s+ManualTimeProvider\b",
        @"\bclass\s+RecordingResponseBody\b",
        @"\bclass\s+GoldenJson\b",
        @"\bclass\s+LoopbackMcpHost\b",
        @"WebApplication\s*\.\s*CreateBuilder\b",
        @"\bUseKestrel\s*\(",
    ];

    [Fact(DisplayName = "[APIL-77] the pin base is abstract and asks its derived fixture for the host's base address")]
    public void The_pin_base_is_abstract_over_a_host_provider()
    {
        var pins = typeof(LegacyWirePinsBase);

        Assert.True(pins.IsAbstract);
        Assert.True(pins.GetMethod("StartHostAsync", Instance)!.IsAbstract);
        Assert.Equal(typeof(Task<Uri>), pins.GetMethod("StartHostAsync", Instance)!.ReturnType);
        Assert.True(pins.GetMethod("StopHostAsync", Instance)!.IsAbstract);
    }

    [Fact(DisplayName = "[APIL-77] every pin method of the base is public, instance and reachable from the derived "
                        + "MapApiLite fixture")]
    public void Every_pin_is_reachable_from_the_derived_fixture()
    {
        var declared = Pins(typeof(LegacyWirePinsBase), BindingFlags.DeclaredOnly);
        var reachable = Pins(typeof(MapApiLiteWirePins), BindingFlags.Default);

        Assert.Equal(11, declared.Length);
        Assert.Equal(declared, reachable);
        Assert.Equal(typeof(LegacyWirePinsBase), typeof(MapApiLiteWirePins).BaseType);
    }

    [Fact(DisplayName = "[APIL-77] the claim trees hold no second ManualTimeProvider, recording body, golden helper "
                        + "or loopback host, and no Kestrel host builder")]
    public void The_claim_trees_hold_no_second_copy_of_the_harness()
    {
        var regexes = Forbidden.Select(pattern => new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(10)));
        var files = ClaimTrees
            .Select(tree => Path.Combine(LibraryTree.Root, tree))
            .Where(Directory.Exists)
            .SelectMany(tree => Directory.EnumerateFiles(tree, "*.cs", SearchOption.AllDirectories))
            .ToArray();

        Assert.Contains(files, file => file.EndsWith("LegacyWirePinsBase.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => regexes.Any(regex => regex.IsMatch(File.ReadAllText(file))));
    }

    private static string[] Pins(Type type, BindingFlags extra) =>
    [
        .. type.GetMethods(BindingFlags.Instance | BindingFlags.Public | extra)
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal),
    ];
}
