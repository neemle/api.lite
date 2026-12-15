using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ToolArgumentDepthTests
{
    private static readonly Lazy<PlacementRun.Unit> Models =
        new(() => Clean(PlacementRun.Library("Shop", PlacementRun.Model)));

    private static string Chain(int levels) => string.Concat(Enumerable.Range(1, levels).Select(level =>
        level < levels
            ? $"public sealed record R{level}(R{level + 1} Next);\n"
            : $"public sealed record R{level}(Guid TenantId);\n"));

    private static string Diamond(int levels) => string.Concat(Enumerable.Range(1, levels).Select(level =>
        level < levels
            ? $"public sealed record R{level}(R{level + 1} A, R{level + 1} B);\n"
            : $"public sealed record R{level}(Guid TenantId);\n"));

    private static List<(string Path, string Name, string? Argument)> Entries(string types, string parameter)
    {
        var tree = GeneratorCompileHarness.Parse(
            ModelRestHosts.Usings + types + $"public class Tools {{ public void Run({parameter} body) {{ }} }}");
        var compilation = GeneratorCompileHarness.Compile(
            "Probe", [tree], GeneratorCompileHarness.PlatformReferences());
        var method = compilation.GetTypeByMetadataName("Tools")!.GetMembers("Run").OfType<IMethodSymbol>().Single();
        return [.. ToolArguments.Of(method)];
    }

    private static string[] Built(string types, string parameter, bool withModels)
    {
        var tool = "public class Tools { " + Tool + $"[Authorize] public Task<Outcome<Thing>> Run({parameter} body) => "
            + Done + "; }\n";
        var source = Hosting + types + tool;
        return withModels
            ? PlacementRun.Build("Host", source, Models.Value).Errors
            : PlacementRun.Build("Host", source).Errors;
    }

    [Theory(DisplayName = "[SEC][APIL-199] R1 a record chain is walked 64 levels deep and no further")]
    [InlineData(63, true)]
    [InlineData(64, true)]
    [InlineData(65, false)]
    [InlineData(70, false)]
    public void A_record_chain_is_bounded(int levels, bool reached)
    {
        var entries = Entries(Chain(levels), "R1");

        Assert.Equal(reached, entries.Any(e => e.Name == "TenantId"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] R1 a wide chain of distinct records stops at the entry cap")]
    public void A_diamond_chain_stops_at_the_cap()
    {
        var entries = Entries(Diamond(40), "R1");

        Assert.Equal(ToolArguments.MaxEntries, entries.Count);
    }

    [Fact(DisplayName = "[SEC][APIL-199] R1 a generic record that nests itself deeper each step is walked finitely")]
    public void A_growing_generic_is_bounded()
    {
        var entries = Entries("public record Node<T>(Node<List<T>> Next);\n", "Node<int>");

        Assert.InRange(entries.Count, 2, 200);
    }

    [Fact(DisplayName = "[SEC][APIL-199] N4 a model named on many paths of one tool is reported once for the tool")]
    public void A_name_on_many_paths_is_one_finding()
    {
        var users = Clean(PlacementRun.Library("Accounts", Users));
        var types = Diamond(12).Replace("Guid TenantId", "Guid UserId", StringComparison.Ordinal);
        var source = Hosting + types + "public class Tools { " + Tool + "[Authorize] "
            + "public Task<Outcome<Thing>> Run(R1 body, Guid userId) => " + Done + "; }\n";

        var errors = PlacementRun.Build("Host", source, users).Errors;

        var finding = Assert.Single(errors, e => e.StartsWith("APILITE064: ", StringComparison.Ordinal));
        Assert.Contains("parameter 'userId' names 'userId'", finding, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-199] R1 a host that references a model library answers a deep or growing "
        + "argument type as one that references none")]
    [InlineData("public record Node<T>(Node<List<T>> Next);\n", "Node<int>")]
    [InlineData("{70}", "R1")]
    public void A_deep_argument_type_is_refused_not_crashed(string types, string parameter)
    {
        var declared = types == "{70}" ? Chain(70) : types;

        var without = Built(declared, parameter, withModels: false);
        var with = Built(declared, parameter, withModels: true);

        Assert.Equal(without, with);
        Assert.StartsWith("APILITE007: ", Assert.Single(with), StringComparison.Ordinal);
    }
}
