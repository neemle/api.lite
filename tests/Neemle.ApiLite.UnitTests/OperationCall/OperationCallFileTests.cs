using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallFileTests : IDisposable
{
    private const string Source = """
        #nullable enable
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Shop
        {
            public sealed record Order(int Number, string? Note);

            [ApiController("orders")]
            public sealed class OrdersController
            {
                [Grpc] [Soap] [Get("one")]
                public Task<Outcome<Order?>> One(CancellationToken ct) => Task.FromResult(Outcome<Order?>.Ok(null));

                [Grpc] [Get("two")]
                public Task<Outcome<int>> Two() => Task.FromResult(Outcome<int>.Ok(2));

                [Soap] [Authorize] [Get("three")] [Put("three")]
                public Task<Outcome<int>> Three() => Task.FromResult(Outcome<int>.Ok(3));

                [Get("rest")]
                public Task<Outcome<int>> Rest() => Task.FromResult(Outcome<int>.Ok(4));
            }
        }
        """;

    private static readonly string Overloads = """
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Shop
        {
            [ApiController("orders")]
            public sealed partial class OrdersController
            {
                [Grpc] [Get("a")]
                public Task<Outcome<int>> Read() => Task.FromResult(Outcome<int>.Ok(1));

                [Grpc] [Get("b")]
                public Task<Outcome<int>> Read(CancellationToken ct) => Task.FromResult(Outcome<int>.Ok(2));

                [Grpc] [Get("c")]
                public partial Task<Outcome<int>> Split();

                [Soap]
                public partial Task<Outcome<int>> Split() => Task.FromResult(Outcome<int>.Ok(3));
            }
        }

        namespace Other
        {
            [ApiController("other")]
            public sealed class OrdersController
            {
                [Soap] [Get("a")]
                public Task<Outcome<int>> Read() => Task.FromResult(Outcome<int>.Ok(1));
            }
        }
        """;

    private const string Catch = "catch (global::System.InvalidOperationException)";

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "apilite-operation-calls-" + Guid.NewGuid().ToString("N"));

    public OperationCallFileTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private static GeneratorCompileHarness.Outcome Run(string source, BuildProperties? properties = null) =>
        Generate(source, properties ?? BuildProperties.None, new ProtocolGenerator());

    private static string[] Actions(string[] files) => [.. files.Select(f => f[..f.LastIndexOf('_')])];

    [Fact(DisplayName = "[APIL-237 AC1] a marked action has one operation call file, whatever protocols and verbs "
        + "it has, and an unmarked action has none")]
    public void One_file_for_each_marked_action()
    {
        var files = Files(Run(Source));

        Assert.Equal(["OrdersController_One", "OrdersController_Three", "OrdersController_Two"], Actions(files));
    }

    [Fact(DisplayName = "[APIL-237 AC1] overloads, like named controllers and the two parts of a partial method each "
        + "get the right files")]
    public void Names_keep_methods_apart()
    {
        var run = Run(Overloads);

        Assert.Equal(
            [
                "APILITE069 Other.OrdersController cannot be carried by SOAP: the classes Other.OrdersController and "
                    + "Shop.OrdersController both give a service named 'Orders'; rename one, or name it on "
                    + "[SoapService]",
                "APILITE069 Shop.OrdersController.Read cannot be carried by gRPC: the methods "
                    + "Shop.OrdersController.Read() and Shop.OrdersController.Read(System.Threading.CancellationToken) "
                    + "both give the operation 'Read' of the service 'Orders'; rename one, or name it on [Grpc]",
            ],
            run.Diagnostics.Select(d => d.Id + " " + d.GetMessage()).Order(StringComparer.Ordinal));
        var files = Files(run);
        Assert.Equal(
            ["OrdersController_Read", "OrdersController_Read", "OrdersController_Read", "OrdersController_Split"],
            Actions(files));
        Assert.Equal(files.Length, files.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact(DisplayName = "[APIL-237 AC1] the name of a call is the method's alone: it stays when another action loses "
        + "its marker")]
    public void A_name_does_not_depend_on_the_other_actions()
    {
        var source = GeneratorCompileHarness.Compile(
            "Names", [GeneratorCompileHarness.Parse(ProtocolFixture.Markers),
                GeneratorCompileHarness.Parse(Source, path: "Shop.cs")],
            GeneratorCompileHarness.WebReferences());
        var fewer = GeneratorCompileHarness.Compile(
            "Names", [GeneratorCompileHarness.Parse(ProtocolFixture.Markers),
                GeneratorCompileHarness.Parse(Source.Replace("[Grpc] [Get(\"two\")]", "[Get(\"two\")]"))],
            GeneratorCompileHarness.WebReferences());

        var all = Files(GeneratorCompileHarness.Run(source, new ProtocolGenerator()));
        var left = Files(GeneratorCompileHarness.Run(fewer, new ProtocolGenerator()));

        Assert.Equal(all.Where(f => !f.StartsWith("OrdersController_Two_", StringComparison.Ordinal)), left);
    }

    [Fact(DisplayName = "under ApiLitePreCompile=true no operation call is written")]
    public void Stood_down_nothing_is_written() => Assert.Empty(Files(Run(Source, PipelineFixture.StoodDown)));

    [Theory(DisplayName = "a controller that cannot be built, and a verb with no route, get no operation call")]
    [InlineData("private OrdersController() { } [Grpc] [Get(\"a\")]", null)]
    [InlineData("[Grpc] [Get]", "CS7036")]
    public void Nothing_to_map_has_no_call(string member, string? error)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Unmapped" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(ProtocolFixture.Markers), GeneratorCompileHarness.Parse(
                "using System.Threading.Tasks; using Neemle.ApiLite; [ApiController(\"orders\")] "
                + "public sealed class OrdersController { " + member
                + " public Task<Outcome<int>> Read() => Task.FromResult(Outcome<int>.Ok(1)); }")],
            GeneratorCompileHarness.WebReferences(),
            doesNotCompile: error is null ? null : new GeneratorCompileHarness.Uncompilable("a verb alone", error));

        Assert.Empty(Files(GeneratorCompileHarness.Run(compilation, new ProtocolGenerator())));
    }

    [Theory(DisplayName = "[APIL-237 AC6] a call has no reflection and compiles with warnings as errors")]
    [InlineData("", "")]
    [InlineData("global::Neemle.ApiLite.Tests.OperationScript.Enter", Catch)]
    public void A_call_compiles_clean_without_reflection(string actor, string uniqueCatch)
    {
        var run = Generate(Source, Properties(actor, uniqueCatch), Application());

        var calls = run.Output.SyntaxTrees
            .Where(t => Path.GetFileName(t.FilePath).StartsWith(Prefix, StringComparison.Ordinal)).ToList();
        Assert.Equal(3, calls.Count);
        var strict = ((CSharpCompilation)run.Output).Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error);
        Assert.Empty(((CSharpCompilation)run.Output).WithOptions(strict).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && calls.Contains(d.Location.SourceTree!)));
        foreach (var text in calls.Select(c => c.ToString()))
        foreach (var banned in new[] { "Reflection", "MakeGeneric", "Activator", "typeof(", ".GetType(" })
            Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-237 AC6] the pre-compile runner writes the calls the compiler does, text for text")]
    public void The_runner_writes_what_the_compiler_writes()
    {
        string[] options = ["AssemblyName=Shop", "Nullable=enable", "ApiLiteUniqueViolationCatch=" + Catch];
        var compiled = GeneratorCompileHarness.Run(
                GeneratorCompileHarness.Compile(
                    "Shop", [GeneratorCompileHarness.Parse(ProtocolFixture.Markers),
                        GeneratorCompileHarness.Parse(Source)],
                    GeneratorCompileHarness.WebReferences()),
                Properties("none", Catch), new ProtocolGenerator())
            .Result.Results.Single().GeneratedSources
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString(), StringComparer.Ordinal);

        var (exit, text, written) = Precompile(options);

        Assert.True(exit == 0, text);
        Assert.Equal(3, compiled.Count);
        Assert.Equal(compiled, written);
    }

    private (int Exit, string Text, Dictionary<string, string> Written) Precompile(string[] options)
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var sources = Write("sources.txt",
            Write("Shop.cs", Source) + "\n" + Write("Markers.cs", ProtocolFixture.Markers) + "\n");
        var references = Write("refs.txt", string.Join("\n", platform));
        var outDir = Path.Combine(root, "out");
        var output = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(
            [outDir, sources, references, .. options], Neemle.ApiLite.Runner.Runner.DefaultGenerators(), output);
        var folder = Path.Combine(outDir, typeof(ProtocolGenerator).FullName!);
        Assert.True(Directory.Exists(folder), output.ToString());
        var written = Directory.GetFiles(folder).ToDictionary(
            f => Path.GetFileName(f), f => File.ReadAllText(f), StringComparer.Ordinal);
        return (exit, output.ToString(), written);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, text);
        return path;
    }
}
