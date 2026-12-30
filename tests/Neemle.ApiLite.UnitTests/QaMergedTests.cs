using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA): a collection whose element a peer generator writes into a namespace several assemblies
// share. The generator under test cannot see the element. Says for each tree whether the build succeeds.
public sealed class QaMergedTests
{
    private sealed class Peer(string text) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) => spc.AddSource("Peer.g.cs", text));
    }

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Edge
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            /*types*/

            /*controller*/
            public sealed class Tools
            {
                /*verb*/
                [McpTool("t.run", Description = "d", Mask = "m", View = typeof(RowView))]
                public Task<Outcome<Row>> Run(/*parameters*/) => throw new NotImplementedException();
            }
            /*host*/
        }
        """;

    // The parameters, the type of the holder record when the collection is a body member, and the peer's namespace.
    private static readonly (string Name, string Parameters, string Types, string Space)[] Cases =
    [
        ("system-list", "List<System.PeerRow> rows", "", "System"),
        ("system-global", "global::System.Collections.Generic.IReadOnlyList<global::System.PeerRow> rows", "", "System"),
        ("system-nested", "List<System.Collections.Generic.PeerRow> rows", "", "System.Collections.Generic"),
        ("apilite", "List<Neemle.ApiLite.PeerRow> rows", "", "Neemle.ApiLite"),
        ("microsoft", "List<Microsoft.Extensions.PeerRow> rows", "", "Microsoft.Extensions"),
        ("own-namespace", "List<Edge.PeerRow> rows", "", "Edge"),
        ("unqualified", "List<PeerRow> rows", "", "Edge"),
        ("array", "System.PeerRow[] rows", "", "System"),
        ("member", "Holder body", "public sealed record Holder(List<System.PeerRow> Rows);", "System"),
        ("lone", "System.PeerRow row", "", "System"),
    ];

    [Fact]
    public void Record()
    {
        foreach (var (name, parameters, types, space) in Cases)
        foreach (var (mode, host) in new[]
                 {
                     ("host", "[McpToolHost] public partial class Host : McpHost;"), ("nohost", ""),
                     ("rest", ""),
                 })
        {
            var source = Source.Replace("/*types*/", types, StringComparison.Ordinal)
                .Replace("/*parameters*/", parameters, StringComparison.Ordinal)
                .Replace("/*host*/", host, StringComparison.Ordinal)
                .Replace("/*controller*/", mode == "rest" ? "[ApiController]" : "", StringComparison.Ordinal)
                .Replace("/*verb*/", mode == "rest" ? "[Post(\"x\")]" : "", StringComparison.Ordinal);
            var compilation = GeneratorCompileHarness.Compile(
                "Edge", source, McpGoldenReferences.All(), uniqueName: false);
            var peer = "namespace " + space + " { public sealed record PeerRow(string A); }";
            var driver = GeneratorCompileHarness.NewDriver(
                    BuildProperties.None, new Peer(peer), new McpToolGenerator(), new ValidationGenerator(),
                    new JsonCodecGenerator(), new SeenMembersGenerator(), new ApiGenerator(),
                    new OpenApiGenerator(), new RegistrationGenerator())
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            var results = driver.GetRunResult();
            var thrown = results.Results.Where(x => x.Exception is not null)
                .Select(x => x.Generator.GetGeneratorType().Name + ":" + x.Exception!.GetType().Name)
                .ToList();
            var told = results.Diagnostics.Where(x => x.Id != "CS8785")
                .Select(x => x.Id + "/" + x.Severity).Distinct().Order(StringComparer.Ordinal).ToList();
            var errors = output.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error)
                .Select(x => x.Id + "@" + x.Location.GetLineSpan().Path.Split('/').Last() + ":"
                    + x.Location.GetLineSpan().StartLinePosition.Line)
                .Order(StringComparer.Ordinal).ToList();
            var builds = errors.Count == 0
                && results.Diagnostics.All(x => x.Severity != DiagnosticSeverity.Error);
            Console.WriteLine($"QAMERGED {name}/{mode} builds={builds} thrown=[{string.Join(",", thrown)}] "
                + $"told=[{string.Join(",", told)}] errors=[{string.Join(",", errors.Take(4))}] n={errors.Count}");
        }
    }
}
