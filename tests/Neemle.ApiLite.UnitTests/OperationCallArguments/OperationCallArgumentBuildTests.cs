using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentBuildTests
{
    private const string Differs =
        "its routes bind its arguments differently and a request cannot say which route it means; give its routes "
        + "the same route and query parameters or remove the marker";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Shop
        {
            public sealed record Payload(string Name);

            [ApiController("routes")]
            public sealed class Routes
            {
                private static Task<Outcome<int>> Ran() => Task.FromResult(Outcome<int>.Ok(1));

                [Grpc] [Get("a/{id}")] [Put("a")] public Task<Outcome<int>> Moved(Guid id) => Ran();

                [Grpc] [Get("b/{id}")] [Put("b/{id?}")] public Task<Outcome<int>> Loosened(string? id) => Ran();

                [Grpc] [Get("c/{id=1}")] [Put("c/{id=2}")] public Task<Outcome<int>> Redefaulted(int id) => Ran();

                [Grpc] [Get("d/{id:int:min(1)}")] public Task<Outcome<int>> Bounded(int id) => Ran();

                [Grpc] [Get("e/{id:int}")] public Task<Outcome<int>> Numbered(string id) => Ran();

                [Soap] [Get("f/{id}")] [Put("f/{ID}")] public Task<Outcome<int>> Alike(Guid id) => Ran();

                [Grpc] [Get("g/{id:long:required}/x")] public Task<Outcome<int>> Typed(long id) => Ran();

                [Grpc] [Get("h/{other:alpha}")] public Task<Outcome<int>> Unread(string? note) => Ran();

                [Grpc] [Post("i/{id}")] public Task<Outcome<int>> Bodied(Guid id, Payload payload) => Ran();

                [Grpc] [Get("j")] [Put("j")] public Task<Outcome<int>> Twice(int page) => Ran();

                [Grpc] [Get("k/{x}/{y}")] [Put("k/{y}/{x}")]
                public Task<Outcome<int>> Swapped(string x, string y) => Ran();

                [Grpc] [Get("l/{id}")] [Put("l/{id:decimal}")]
                public Task<Outcome<int>> Narrowed(decimal id) => Ran();
            }
        }
        """;

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Run = new(() => Generate(
        Source, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator()));

    [Fact(DisplayName = "[APIL-240] routes that bind differently, and a route rule only REST's router checks, are "
        + "build errors on a protocol and nothing else is reported")]
    public void What_a_request_cannot_carry_is_a_build_error()
    {
        const string Rule = ", which only REST's router checks; check the value in the action instead, or remove the "
            + "marker";

        Assert.Equal(
            [
                "APILITE069 Shop.Routes.Bounded cannot be carried by gRPC: its route constrains 'id' with 'min(1)'"
                    + Rule,
                "APILITE069 Shop.Routes.Loosened cannot be carried by gRPC: " + Differs,
                "APILITE069 Shop.Routes.Moved cannot be carried by gRPC: " + Differs,
                "APILITE069 Shop.Routes.Narrowed cannot be carried by gRPC: " + Differs,
                "APILITE069 Shop.Routes.Numbered cannot be carried by gRPC: its route constrains 'id' with 'int'"
                    + Rule,
                "APILITE069 Shop.Routes.Redefaulted cannot be carried by gRPC: " + Differs,
            ],
            ProtocolFixture.Messages(Run.Value));
        Assert.All(Run.Value.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.DoesNotContain(Run.Value.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "[APIL-240] an action with a body has no call yet, and one without has")]
    public void A_body_has_no_call()
    {
        var calls = Files(Run.Value).Select(x => x[..x.LastIndexOf('_')]);

        Assert.Equal(["Routes_Alike", "Routes_Swapped", "Routes_Twice", "Routes_Typed", "Routes_Unread"], calls);
    }

    [Fact(DisplayName = "[APIL-240] every call that binds arguments compiles with warnings as errors and has no "
        + "reflection")]
    public void The_calls_compile_clean()
    {
        var run = ArgumentRun.Generated();

        var calls = run.Output.SyntaxTrees
            .Where(t => Path.GetFileName(t.FilePath).StartsWith(Prefix, StringComparison.Ordinal)).ToList();
        var strict = ((CSharpCompilation)run.Output).Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error);

        Assert.Equal(26, calls.Count);
        Assert.Empty(((CSharpCompilation)run.Output).WithOptions(strict).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && calls.Contains(d.Location.SourceTree!))
            .Select(d => d.Id + " " + d.GetMessage()));
        foreach (var text in calls.Select(c => c.ToString()))
        foreach (var banned in new[] { "Reflection", "MakeGeneric", "Activator", "typeof(", ".GetType(" })
            Assert.DoesNotContain(banned, text, StringComparison.Ordinal);
    }
}
