using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221): what each generator does with an attribute constant another generator supplies. Prints only.
public sealed class QaPeerKindsTests
{
    private const string Peer = """
        namespace Wire { public static class PeerTexts { public const string A = "a"; public const int N = 3; } }
        """;

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            /*types*/
            /*controller*/
            public sealed class Things
            {
                /*verb*/
                public Task<Outcome<Row>> Read(/*parameters*/) => throw new NotImplementedException();
            }
            /*host*/
        }
        """;

    private const string Host = "[McpToolHost] public partial class Host : McpHost;";
    private const string Tool = "[McpTool(\"thing.read\", Description = \"d\", Mask = \"m\", View = typeof(RowView))]";

    private static readonly (string Name, string Types, string Controller, string Verb, string Parameters,
        string Hosted)[] Cases =
    [
        ("rest-param", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(\"k\", Values = new[] { PeerTexts.A })] string kind", ""),
        ("rest-param-mixed", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(\"k\", Values = new[] { \"b\", PeerTexts.A })] string kind", ""),
        ("rest-param-typed", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(\"k\", Values = new string[] { PeerTexts.A })] string kind", ""),
        ("rest-param-maxlength", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(\"k\", MaxLength = PeerTexts.N)] string kind", ""),
        ("rest-param-mixed-maxlength", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(\"k\", MaxLength = PeerTexts.N, MinLength = 1)] string kind", ""),
        ("rest-param-description", "", "[ApiController]", "[Get(\"x\")]",
            "[ApiParam(PeerTexts.A, MinLength = 1)] string kind", ""),
        ("rest-body-member", "public sealed record Put([property: ApiParam(\"t\", Values = new[] { PeerTexts.A })] "
            + "string Tag);", "[ApiController]", "[Post(\"x\")]", "Put put", ""),
        ("rest-body-twinned", "public sealed record Put([property: OneOf(\"a\"), ApiParam(\"t\", "
            + "Values = new[] { PeerTexts.A })] string Tag);", "[ApiController]", "[Post(\"x\")]", "Put put", ""),
        ("tool-param", "", "", Tool, "[ApiParam(\"k\", Values = new[] { PeerTexts.A })] string kind", Host),
        ("tool-param-rest", "", "[ApiController]", "[Get(\"x\")] " + Tool,
            "[ApiParam(\"k\", Values = new[] { PeerTexts.A })] string kind", Host),
        ("tool-member", "public sealed record Put([property: ApiParam(\"t\", Values = new[] { PeerTexts.A })] "
            + "string Tag);", "", Tool, "Put put", Host),
        ("tool-arguments", "", "",
            "[McpTool(\"thing.read\", Description = \"d\", Mask = \"m\", View = typeof(RowView), "
            + "Arguments = new[] { PeerTexts.A })]", "string kind", Host),
        ("oneof", "public sealed record Put([property: OneOf(PeerTexts.A)] string Tag);", "[ApiController]",
            "[Post(\"x\")]", "Put put", ""),
    ];

    [Fact]
    public void Say()
    {
        foreach (var c in Cases)
        {
            var source = Source.Replace("/*types*/", c.Types).Replace("/*controller*/", c.Controller)
                .Replace("/*verb*/", c.Verb).Replace("/*parameters*/", c.Parameters).Replace("/*host*/", c.Hosted);
            Run(c.Name, source);
        }
    }

    private static void Run(string name, string source)
    {
        var compilation = GeneratorCompileHarness.Compile("Kinds", source, McpGoldenReferences.All());
        var driver = GeneratorCompileHarness.NewDriver(
                BuildProperties.None, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(),
                new ValidationGenerator(), new JsonCodecGenerator(), new SeenMembersGenerator(),
                new PeerTestDoubles.TextGenerator(Peer))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        foreach (var run in driver.GetRunResult().Results)
        {
            var generator = run.Generator.GetGeneratorType().Name;
            if (run.Exception is { } failure)
                Console.WriteLine($"QAKINDS {name} {generator} THREW {failure.Message.Split('.')[0]}");
            else
                foreach (var told in run.Diagnostics)
                    Console.WriteLine($"QAKINDS {name} {generator} {told.Id} {told.GetMessage()}");
        }

        var errors = output.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
        var files = output.SyntaxTrees.Count() - 1;
        Console.WriteLine($"QAKINDS {name} files={files} errors={errors.Length} "
            + string.Join(" | ", errors.Take(2).Select(x => x.Id)));
        foreach (var tree in output.SyntaxTrees.Where(x => x.FilePath.Contains("Endpoints")))
            foreach (var line in tree.ToString().Split('\n').Where(x => x.Contains("kind") && x.Contains("if")).Take(3))
                Console.WriteLine($"QAKINDS {name} emitted {line.Trim()}");
    }
}
