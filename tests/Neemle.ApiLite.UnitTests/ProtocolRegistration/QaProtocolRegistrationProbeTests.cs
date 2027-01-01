using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolRegistrationRun;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class QaProtocolRegistrationProbeTests
{
    private const string Wide = """
        namespace Alpha
        {
            public sealed class Store;
            public sealed class Cache<T>;

            [ApiController("items")]
            [Authorize(Scheme = "jwt")]
            public sealed partial class ItemsController(Store store, IEnumerable<Cache<int>> caches, Lazy<Store[]> lazy)
            {
                public object[] Held => [store, caches, lazy];

                [Grpc] [Get("a")] public Task<IResult> A() => null!;
                [Grpc] [Authorize] [Get("b")] public Task<IResult> B() => null!;
                [Grpc] [Authorize(Scheme = "pat")] [Get("c")] [Post("c")] public Task<IResult> C() => null!;
                [Grpc] [Get("d")] public Task<IResult> D() => null!;
                [Grpc] [Get("d/{id}")] public Task<IResult> D(Guid id) => null!;
            }
        }

        namespace Beta
        {
            public sealed class Store;

            [ApiController("others")]
            public sealed class ItemsController(Store store)
            {
                public Store Store => store;

                [Grpc] [Get("me")] public Task<IResult> Me([CurrentUser] Guid user) => null!;
            }
        }
        """;

    private const string WideSecondPart = """
        namespace Alpha
        {
            public sealed partial class ItemsController
            {
                [Grpc] [RequirePermission("items.erase")] [Delete("e")] public Task<IResult> E() => null!;
            }
        }
        """;

    private const string Chain = ModelRestHosts.LeaseVibeTypes + """
        [ApiController("chain")]
        public sealed class ChainController
        {
            [Grpc] [Authorize] [Get("{tenantId}/s/{scopeId}")]
            public Task<IResult> Read(Guid tenantId, Guid scopeId) => null!;

            [Grpc] [Authorize] [LvMutate] [Get("m/{scopeId}")]
            public Task<IResult> Mutate(Guid scopeId) => null!;

            [Grpc] [Authorize] [LvKeyed("billing")] [Get("k/{tenantId}")]
            public Task<IResult> Keyed(Guid tenantId) => null!;

            [Grpc] [RequirePermission("p.read")] [AuditPermissionDenial("entity", "read")] [Get("p/{scopeId}")]
            public Task<IResult> Permitted(Guid scopeId) => null!;

            [Grpc] [RequirePermission("p.any")] [Get("any")]
            public Task<IResult> Unscoped() => null!;
        }
        """;

    [Fact(DisplayName = "[APIL-275 QA] two namespaces, partial files, overloads, two verbs and schemes match REST")]
    public void Wide_parity()
    {
        var compilation = Compile(Wide).AddSyntaxTrees(
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + WideSecondPart, path: "Second.cs"));
        IIncrementalGenerator[] generators = [new ProtocolRegistrationProbe(), .. Rest()];
        var run = GeneratorCompileHarness.Run(compilation, generators);
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        var (rest, protocols) = Registered(run);
        var expected = Full(Assert.Single(rest).Requires);
        var actual = Full(Assert.Single(protocols).Requires);

        Assert.Equal(expected, actual);
        Assert.Contains(actual, line => line.StartsWith("Neemle.ApiLite.IAuthorizer |", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.StartsWith("Alpha.Store |", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.StartsWith("Beta.Store |", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.EndsWith("| pat", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.EndsWith("| jwt", StringComparison.Ordinal));
        AssertStrict(run);
    }

    [Fact(DisplayName = "[APIL-275 QA] model chain, gates, facts, denial audit and plain permission match REST")]
    public void Chain_parity()
    {
        var run = Generate(Chain, ModelRestHosts.LeaseVibe, Rest());

        var (rest, protocols) = Registered(run);
        var expected = Full(Assert.Single(rest).Requires);
        var actual = Full(Assert.Single(protocols).Requires);

        Assert.Equal(expected, actual);
        Assert.Contains(actual, line => line.StartsWith("LvAccess |", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.StartsWith("LvAudit |", StringComparison.Ordinal));
        Assert.Contains(actual, line => line.StartsWith("Neemle.ApiLite.IAuthorizer |", StringComparison.Ordinal));
        AssertStrict(run);
    }

    [Fact(DisplayName = "[APIL-275 QA] a protocol that marks nothing writes no file beside one that does")]
    public void Only_the_marking_protocol_writes()
    {
        var run = Generate(Shop);

        Assert.Equal([Grpc], Files(run));
        Assert.Equal(AuthSurface.Grpc, Assert.Single(Registered(run).Protocols).Surface);
    }

    [Fact(DisplayName = "[APIL-275 QA] a marked action inherited from a plain base class registers nothing")]
    public void Inherited_marker_registers_nothing()
    {
        var run = Generate("""
            public class Base
            {
                [Grpc] [Get("")] public Task<IResult> Read() => null!;
            }

            [ApiController("d")]
            public sealed class DerivedController : Base;
            """);

        Assert.Empty(Files(run));
    }

    [Fact(DisplayName = "[APIL-275 QA] a constructor change in another file rewrites the registration")]
    public void A_dependency_change_is_not_stale()
    {
        var actions = """
            public sealed class First;
            public sealed class Second;

            [ApiController("parts")]
            public sealed partial class PartsController
            {
                [Grpc] [Get("")] public Task<IResult> Read() => null!;
            }
            """;
        var before = GeneratorCompileHarness.Parse(
            ModelRestHosts.Usings
            + "public sealed partial class PartsController { public PartsController(First x) { } }", path: "Ctor.cs");
        var after = GeneratorCompileHarness.Parse(
            ModelRestHosts.Usings
            + "public sealed partial class PartsController { public PartsController(Second x) { } }", path: "Ctor.cs");
        var compilation = Compile(actions).AddSyntaxTrees(before);
        var driver = PipelineFixture.Driver(new ProtocolRegistrationProbe(), BuildProperties.None)
            .RunGenerators(compilation);

        var first = Text(driver);
        var second = Text(driver.RunGenerators(compilation.ReplaceSyntaxTree(before, after)));

        Assert.Contains("global::First", first, StringComparison.Ordinal);
        Assert.Contains("global::Second", second, StringComparison.Ordinal);
        Assert.DoesNotContain("global::First", second, StringComparison.Ordinal);
    }

    private static string Text(GeneratorDriver driver) =>
        Assert.Single(driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources)).SourceText.ToString();

    private static string[] Full(IReadOnlyList<ApiLiteRequirement> requires) =>
        [.. requires.Select(r => r.Service + " | " + r.NeededBy + " | " + r.Schemes)];

    private static void AssertStrict(GeneratorCompileHarness.Outcome run)
    {
        var output = (CSharpCompilation)run.Output;
        var paths = run.Result.Results.SelectMany(r => r.GeneratedSources)
            .Where(s => s.HintName is Grpc or Soap)
            .Select(s => s.SyntaxTree.FilePath)
            .ToList();
        var strict = output.WithOptions(output.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        Assert.NotEmpty(paths);
        Assert.Empty(strict.GetDiagnostics().Where(d =>
            d.Severity == DiagnosticSeverity.Error && paths.Contains(d.Location.SourceTree?.FilePath ?? "")));
    }
}
