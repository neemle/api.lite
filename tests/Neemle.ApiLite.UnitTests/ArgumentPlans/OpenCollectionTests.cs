using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: a collection written without its element type does not compile. Its element is an error type that belongs
// to no assembly, and a tool that takes one is refused like any other it cannot bind: no generator may throw.
[Trait("Layer", "Unit")]
public sealed class OpenCollectionTests
{
    private static readonly GeneratorCompileHarness.Uncompilable NoElementType = new(
        "the collection is written without its element type", "CS7003 Unexpected use of an unbound generic name");

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Open
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            /*types*/
            public sealed class Things
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(RowView))]
                public Task<Outcome<Row>> Read(/*parameters*/) => throw new NotImplementedException();
            }
            [McpToolHost] public partial class Host : McpHost;
        }
        """;

    [Theory(DisplayName = "[APIL-221] a tool that takes a collection with no element type is APILITE007 and no "
        + "generator throws")]
    [InlineData("", "List<> items")]
    [InlineData("", "IReadOnlyList<> items")]
    [InlineData("public sealed record Put(List<> Items);", "Put put")]
    [InlineData("public sealed record Put(IReadOnlyList<> Items);", "Put put")]
    public void The_tool_is_refused(string types, string parameters)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "OpenCollection", Source.Replace("/*types*/", types).Replace("/*parameters*/", parameters),
            McpGoldenReferences.All(), NoElementType);

        var outcome = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new SeenMembersGenerator());

        Assert.All(outcome.Result.Results, x => Assert.Null(x.Exception));
        var tools = outcome.Result.Results.Single(x => x.Generator.GetGeneratorType() == typeof(McpToolGenerator));
        Assert.Contains(tools.Diagnostics, x => x.Id == "APILITE007");
    }
}
