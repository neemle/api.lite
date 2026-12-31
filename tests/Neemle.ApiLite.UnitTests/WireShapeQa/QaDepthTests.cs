using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// QA APIL-222: list and map steps now count toward the depth. Over chains of distinct types around the limit, the walk
// refuses a request body exactly where REST's OpenAPI walk does, so it refuses no body REST describes in full.
public sealed class QaDepthTests
{
    [Theory]
    [InlineData("plain", "C{0}?", 58, 70)]
    [InlineData("list", "List<C{0}>?", 26, 38)]
    [InlineData("array", "C{0}[]?", 26, 38)]
    [InlineData("map", "Dictionary<string, C{0}>?", 26, 38)]
    [InlineData("list of list", "List<List<C{0}>>?", 16, 26)]
    public void The_walk_refuses_where_openapi_does(string kind, string next, int from, int to)
    {
        var differences = new List<string>();
        var refused = 0;
        for (var links = from; links <= to; links++)
        {
            foreach (var tail in new[] { "string", "List<string>" })
            {
                var types = string.Concat(Enumerable.Range(0, links).Select(i =>
                        $"public sealed class C{i} {{ public {string.Format(next, i + 1)} Next {{ get; set; }} }}\n"))
                    + $"public sealed class C{links} {{ public {tail}? Leaf {{ get; set; }} }}";
                var compilation = WireShapeFixture.Compile(
                    types, "[Post(\"take\")] public Task<Outcome<C0>> Take(C0 body) => null!;");

                var shape = WireShapeFixture.Read(compilation, "Take");
                var openApi = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator())
                    .Diagnostics.Any(d => d.Id == "APILITE066");
                var codec = GeneratorCompileHarness.Run(compilation, new JsonCodecGenerator())
                    .Diagnostics.Any(d => d.Id == "JSONLITE001");
                var walk = shape.Reasons.Any(r => r.StartsWith("body.", StringComparison.Ordinal));
                var result = shape.Reasons.Any(r => r.StartsWith("result.", StringComparison.Ordinal));
                if (walk) refused++;
                Console.WriteLine(
                    $"QA {kind} links={links} tail={tail} openApi={openApi} walk={walk} result={result} codec={codec}");
                if (walk != openApi) differences.Add($"links={links} tail={tail}: openApi={openApi} walk={walk}");
                if (result != walk) differences.Add($"links={links} tail={tail}: body={walk} result={result}");
            }
        }

        Assert.Empty(differences);
        Assert.InRange(refused, 1, (to - from) * 2 + 1);
    }
}
