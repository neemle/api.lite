using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolRegistrationRun;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolRegistrationFileTests
{
    [Fact(DisplayName = "[APIL-275 AC2] two protocols of one assembly give two registrations in two files, each "
        + "with the services of its own actions")]
    public void Each_protocol_has_its_own_file()
    {
        var run = Generate(Shop + Unmarked);

        Assert.Equal([Grpc, Soap], Files(run));
        var protocols = Registered(run).Protocols;
        Assert.Equal([AuthSurface.Grpc, AuthSurface.Soap], protocols.Select(m => m.Surface).Order());
        Assert.Equal(
            ["IAdmissionStage | VaultController.Read", "Vault | VaultController (constructor)"],
            Stated(protocols.Single(m => m.Surface == AuthSurface.Soap).Requires));
    }

    [Theory(DisplayName = "[APIL-275 AC3] a registration compiles with warnings as errors and has no reflection")]
    [InlineData(Shop + Unmarked, "")]
    [InlineData(Things, ModelRestHosts.LeaseVibe)]
    public void A_registration_compiles_clean_without_reflection(string types, string declarations)
    {
        var run = Generate(types, declarations);
        var output = (CSharpCompilation)run.Output;
        var written = run.Result.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SyntaxTree).ToList();
        var trees = output.SyntaxTrees.Where(t => written.Any(w => w.FilePath == t.FilePath)).ToList();

        var strict = output.WithOptions(output.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        Assert.Equal(written.Count, trees.Count);
        Assert.Empty(strict.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && trees.Contains(d.Location.SourceTree!)));
        foreach (var text in trees.Select(t => t.ToString()))
        foreach (var banned in new[] { "Reflection", "MakeGeneric", "Activator", ".GetType(", ".GetMethod(" })
            Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-275 AC4] with no marked action that REST maps there is no file and no registration")]
    [InlineData("[ApiController(\"a\")] public sealed class C { [Get(\"\")] public Task<IResult> M() => null!; }")]
    [InlineData("public sealed class C { [Grpc] [Soap] [Get(\"\")] public Task<IResult> M() => null!; }")]
    [InlineData("[ApiController(\"a\")] public sealed record C "
        + "{ [Grpc] [Soap] [Get(\"\")] public Task<IResult> M() => null!; }")]
    [InlineData("[ApiController(\"a\")] public sealed class C "
        + "{ [Grpc] [Soap] public Task<IResult> M() => null!; }")]
    [InlineData("[ApiController(\"a\")] public sealed class C "
        + "{ private C() { } [Grpc] [Soap] [Get(\"\")] public Task<IResult> M() => null!; }")]
    public void No_marked_action_gives_no_registration(string types)
    {
        var run = Generate(types);

        Assert.Empty(Files(run));
        Assert.Empty(Registered(run).Protocols);
    }

    [Fact(DisplayName = "[APIL-275] an unrelated edit leaves the read of each marked action cached, and the read "
        + "holds no compilation")]
    public void The_read_is_cached()
    {
        var compilation = Compile(Shop);
        var step = "Grpc" + ProtocolRegistrationProbe.ReadStep;
        var driver = PipelineFixture.Driver(new ProtocolRegistrationProbe(), BuildProperties.None)
            .RunGenerators(compilation);

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));

        var read = PipelineFixture.Read(driver, step);
        Assert.Equal(4, read.Count);
        Assert.All(read, r => Assert.True(
            r.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"{r.Reason}"));
        Assert.All(read, r => Assert.Null(PipelineFixture.Retained(r.Value)));
    }
}
