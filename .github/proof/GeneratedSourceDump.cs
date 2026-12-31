using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Throwaway (APIL-271 AC2): writes the generated REST source of one fixture in every body configuration, so that the
// base and the head can be compared byte for byte.
public sealed class GeneratedSourceDump
{
    private const string Fixture = """
        #nullable enable
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Fx;

        public sealed class Line { public required string Sku { get; set; } }

        public sealed class Item
        {
            [Required, MaxLength(3)] public string? Name { get; set; }
            public required int Count { get; set; }
            [Check(nameof(Even))] public int Step { get; set; }
            [Valid] public List<Line> Lines { get; set; } = new();
            [McpConfiguredMap] public Dictionary<string, object?>? Bag { get; set; }
            [McpConfiguredMap(AllowsObjectValues = true)] public Dictionary<string, object?>? More { get; set; }
            public static bool Even(int value) => value % 2 == 0;
        }

        public sealed class Bare
        {
            public required string Title { get; set; }
            public string Note { get; set; } = "";
        }

        public sealed class Plain { public string? Text { get; set; } }

        public sealed class Ruled { [Required] public string? Name { get; set; } }

        public struct Point { [Minimum(1)] public int X { get; set; } }

        public struct Spot { public required int Y { get; set; } }

        public sealed partial class Ctx : JsonSerializerContext { }

        [ApiController]
        public sealed class Bodies
        {
            [Post("item")] public Task<IResult> Make(Item body) => null!;
            [Post("bare")] public Task<IResult> Keep(Bare body) => null!;
            [Post("plain")] public Task<IResult> Free(Plain body) => null!;
            [Post("ruled")] public Task<IResult> Rule(Ruled body) => null!;
            [Post("point")] public Task<IResult> At(Point body) => null!;
            [Post("maybe")] public Task<IResult> Maybe(Point? body) => null!;
            [Post("spot")] public Task<IResult> Need(Spot? body) => null!;
            [Post("list")] public Task<IResult> All(List<Line> body) => null!;
        }
        """;

    [Fact]
    public void Dump()
    {
        var into = Path.Combine(LibraryTree.Root, ".dev-temp", "dump");
        Directory.CreateDirectory(into);
        foreach (var json in new[] { "jsonlite", "stj" })
        foreach (var errors in new[] { "first", "list" })
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteJson"] = json,
                ["build_property.ApiLiteValidationErrors"] = errors,
            };
            var compilation = GeneratorCompileHarness.Compile(
                "Dumped", [GeneratorCompileHarness.Parse(Fixture)], GeneratedFixture.HostReferences());
            var run = GeneratorCompileHarness.Run(compilation, new BuildProperties(values), new ApiGenerator());
            var text = run.Text(EndpointRuntimeHarness.EndpointsFile);
            Assert.Contains("__missing", text);
            File.WriteAllText(Path.Combine(into, json + "-" + errors + ".cs"), text);
            File.WriteAllText(
                Path.Combine(into, json + "-" + errors + ".diagnostics.txt"),
                string.Join("\n", run.Diagnostics.Select(d => d.ToString()).Order(StringComparer.Ordinal)));
        }
    }
}
