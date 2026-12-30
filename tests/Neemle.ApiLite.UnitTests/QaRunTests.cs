using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA delta): the silent cases, run. Each host is built with the value from a peer generator and
// with the same text in source, its one endpoint is sent one body, and what the action was handed is printed.
public sealed class QaRunTests
{
    private sealed class Peer(string text) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) => spc.AddSource("Peer.g.cs", text));
    }

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public static class Log { public static string Seen = "the action did not run"; }
            public sealed record Row(string A);
            /*types*/
            [ApiController] public sealed class Things
            {
                [Post("x")] public Task<Outcome<Row>> Send(Put put)
                {
                    Log.Seen = /*seen*/;
                    return Task.FromResult(Outcome<Row>.Ok(new Row("r")));
                }
            }
        }
        """;

    private const string Texts = "namespace Wire { public static class PeerTexts "
        + "{ public const string A = \"a\"; public const int N = 3; } }";

    private static readonly (string Id, string Types, string Seen, string Body, string Props)[] Cases =
    [
        ("default-int", "public sealed record Put(string Tag, int N = PeerTexts.N);", "\"N=\" + put.N",
            "{\"tag\":\"t\"}", ""),
        ("default-string", "public sealed record Put(string Tag, string Name = PeerTexts.A);", "\"Name=\" + put.Name",
            "{\"tag\":\"t\"}", ""),
        ("enum-oneof", "public enum Color { Red = PeerTexts.N, Green, Blue = 10 } "
            + "public sealed record Put([property: OneOf(typeof(Color))] string C);", "\"C=\" + put.C",
            "{\"c\":\"Red\"}", ""),
        ("enum-name", "public enum Color { Red = PeerTexts.N, Green, Blue = 10 } public sealed record Put(Color C);",
            "\"C=\" + put.C", "{\"c\":\"Red\"}", "JsonLiteEnumStyle=String"),
        ("configured-name", "public sealed class WireNameAttribute(string name) : Attribute "
            + "{ public string Name => name; } public sealed record Put([property: WireName(PeerTexts.A)] string Tag);",
            "\"Tag=\" + put.Tag", "{\"a\":\"v\"}", "JsonLiteNameAttributes=Wire.WireNameAttribute"),
    ];

    [Fact]
    public async Task Say()
    {
        foreach (var item in Cases)
        foreach (var peer in new[] { true, false })
        {
            var source = Source.Replace("/*types*/", item.Types, StringComparison.Ordinal)
                .Replace("/*seen*/", item.Seen, StringComparison.Ordinal);
            var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(source) };
            if (!peer) trees.Add(CSharpSyntaxTree.ParseText(Texts));
            var compilation = CSharpCompilation.Create(
                "QaRun_" + Guid.NewGuid().ToString("N"), trees, EndpointRuntimeHarness.References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var values = item.Props.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .ToDictionary(x => "build_property." + x.Split('=')[0], x => x.Split('=')[1], StringComparer.Ordinal);
            var generators = new List<IIncrementalGenerator>
            {
                new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new SeenMembersGenerator(),
            };
            if (peer) generators.Add(new Peer(Texts));
            GeneratorCompileHarness.NewDriver(new BuildProperties(values), [.. generators])
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var told);
            var side = peer ? "peer" : "twin";
            var errors = told.Where(x => x.Severity == DiagnosticSeverity.Error).Select(x => x.Id).ToArray();
            using var bytes = new MemoryStream();
            var emit = output.Emit(bytes);
            var failed = emit.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).Select(x => x.Id);
            Console.WriteLine($"QARUN {item.Id} {side} generatorErrors=[{string.Join(",", errors)}] "
                + $"compileErrors=[{string.Join(",", failed)}]");
            if (!emit.Success)
            {
                foreach (var wrong in emit.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).Take(2))
                    Console.WriteLine($"QARUN {item.Id} {side} why| {wrong.Location.SourceTree?.FilePath} "
                        + $"{wrong.GetMessage()} :: {wrong.Location.SourceTree?.GetText().Lines[wrong.Location.GetLineSpan().StartLinePosition.Line]}");
                continue;
            }
            try
            {
                var assembly = System.Reflection.Assembly.Load(bytes.ToArray());
                await using var services = EndpointRuntimeHarness.BaseServices("u").BuildServiceProvider();
                var endpoint = EndpointRuntimeHarness.Endpoints(assembly, services).Single();
                var answer = await EndpointRuntimeHarness.InvokeAsync(
                    endpoint, services, new Dictionary<string, string>(), ctx =>
                    {
                        var body = Encoding.UTF8.GetBytes(item.Body);
                        ctx.Request.Method = "POST";
                        ctx.Request.ContentType = "application/json";
                        ctx.Request.ContentLength = body.Length;
                        ctx.Request.Body = new MemoryStream(body);
                    });
                var seen = assembly.GetType("Wire.Log")!.GetField("Seen")!.GetValue(null);
                var text = answer.Text.Length > 160 ? answer.Text.Substring(0, 160) : answer.Text;
                Console.WriteLine($"QARUN {item.Id} {side} sent={item.Body} status={answer.StatusCode} seen=({seen}) "
                    + $"answer={text}");
            }
            catch (Exception failure)
            {
                var inner = failure.GetBaseException();
                var seen = output.AssemblyName;
                Console.WriteLine($"QARUN {item.Id} {side} threw {inner.GetType().Name}: {inner.Message} ({seen})");
            }
        }
    }
}
