using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolGeneratorTests
{
    private const string Unmarked = """
        [Get("one")] public Task Read() => Task.CompletedTask;
        [Post("")] public Task Add() => Task.CompletedTask;
        public Task Reset() => Task.CompletedTask;
        """;

    [Theory(DisplayName = "[APIL-236 AC1] without a marker the generator writes no file and reports nothing")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public void No_marker_gives_nothing(string json)
    {
        var declared = Run(Compile(Orders(Unmarked)), Json(json));
        var undeclared = Run(
            GeneratorCompileHarness.Compile(
                "Plain", Orders(Unmarked), GeneratorCompileHarness.ShippedReferences()),
            Json(json));

        foreach (var outcome in new[] { declared, undeclared })
        {
            Assert.Empty(outcome.Result.GeneratedTrees);
            Assert.Empty(outcome.Diagnostics);
        }
    }

    [Fact(DisplayName = "[APIL-236 AC2] a marked action of each verb is refused by nothing on either protocol")]
    public void A_marked_action_is_accepted() => Assert.Empty(Messages(Run(Compile(Marked))));

    [Theory(DisplayName = "[APIL-236 AC2] a marker on a method with no verb is an error at the marker that names the "
        + "action, the protocol and the reason")]
    [InlineData("Grpc", "gRPC")]
    [InlineData("Soap", "SOAP")]
    public void A_marker_without_a_verb_is_refused(string marker, string protocol)
    {
        var source = Orders($"[{marker}] public Task Reset() => Task.CompletedTask;");

        var reported = Assert.Single(Run(Compile(source)).Diagnostics);

        Assert.Equal("APILITE069", reported.Id);
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Equal(
            $"Shop.OrdersController.Reset cannot be carried by {protocol}: {NoVerb}", reported.GetMessage());
        var at = reported.Location.GetLineSpan();
        Assert.Equal("Shop.cs", at.Path);
        var line = source.Split('\n')[at.StartLinePosition.Line];
        Assert.Equal(line.IndexOf(marker, StringComparison.Ordinal), at.StartLinePosition.Character);
        Assert.Equal(marker.Length, reported.Location.SourceSpan.Length);
    }

    [Fact(DisplayName = "[APIL-236 AC2] a method with both markers is refused once for each protocol")]
    public void Each_protocol_refuses_for_itself() =>
        Assert.Equal(
            [
                "APILITE069 Shop.OrdersController.Reset cannot be carried by SOAP: " + NoVerb,
                "APILITE069 Shop.OrdersController.Reset cannot be carried by gRPC: " + NoVerb,
            ],
            Messages(Run(Compile(Orders("[Grpc] [Soap] public Task Reset() => Task.CompletedTask;")))));

    [Theory(DisplayName = "[APIL-236 AC2] a marked verb method REST maps no action of is refused, not passed over")]
    [InlineData("public class Probe")]
    [InlineData("[ApiController(\"probe\")] public record Probe")]
    public void A_class_REST_does_not_map_is_refused(string declaration) =>
        Assert.Equal(
            ["APILITE069 Shop.Probe.Read cannot be carried by gRPC: " + NoController],
            Messages(Run(Compile(Source(
                declaration + " { [Grpc] [Get(\"one\")] public Task Read() => Task.CompletedTask; }")))));

    [Fact(DisplayName = "[APIL-236 AC2] a verb of a base class is not inherited, so its marker is refused there")]
    public void A_marker_of_a_base_class_is_refused() =>
        Assert.Equal(
            ["APILITE069 Shop.Shared.Read cannot be carried by gRPC: " + NoController],
            Messages(Run(Compile(Source("""
                public abstract class Shared
                {
                    [Grpc] [Get("one")] public Task Read() => Task.CompletedTask;
                }

                [ApiController("orders")]
                public sealed class OrdersController : Shared;
                """)))));

    [Fact(DisplayName = "[APIL-236] a marker is matched by its metadata name: under an alias it counts, and a like "
        + "named attribute of another namespace does not")]
    public void A_marker_is_matched_by_metadata_name()
    {
        var aliased = Compile(
            "using Marked = Neemle.ApiLite.GrpcAttribute;\n"
            + Orders("[Marked] public Task Reset() => Task.CompletedTask;"));
        var other = Compile(
            Orders("[Other.Grpc] public Task Reset() => Task.CompletedTask;")
            + "namespace Other { public sealed class GrpcAttribute : System.Attribute; }");

        Assert.Equal(
            ["APILITE069 Shop.OrdersController.Reset cannot be carried by gRPC: " + NoVerb], Messages(Run(aliased)));
        Assert.Empty(Messages(Run(other)));
    }

    [Theory(DisplayName = "[APIL-236 AC3] ApiLiteJson=stj with a marker is an error for each marked action")]
    [InlineData("Grpc", "gRPC")]
    [InlineData("Soap", "SOAP")]
    public void Stj_with_a_marker_is_refused(string marker, string protocol)
    {
        var source = Orders($"[{marker}] [Get(\"one\")] public Task Read() => Task.CompletedTask;");

        Assert.Equal(
            [$"APILITE069 Shop.OrdersController.Read cannot be carried by {protocol}: {Stj}"],
            Messages(Run(Compile(source), Json(" stj "))));
        Assert.Empty(Messages(Run(Compile(source), Json("jsonlite"))));
    }

    [Fact(DisplayName = "[APIL-236 AC3] a marked method with no verb under stj is told both reasons")]
    public void Every_reason_is_told() =>
        Assert.Equal(
            [
                "APILITE069 Shop.OrdersController.Reset cannot be carried by gRPC: " + Stj,
                "APILITE069 Shop.OrdersController.Reset cannot be carried by gRPC: " + NoVerb,
            ],
            Messages(Run(Compile(Unverbed), Json("stj"))));

    [Theory(DisplayName = "[APIL-236 AC4] a marked method of a referenced project is that project's: this one writes "
        + "and reports nothing for it")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_marker_of_a_referenced_project_is_not_read(bool compilationReference)
    {
        var library = Compile(Unverbed);
        var reference = compilationReference
            ? library.ToMetadataReference()
            : GeneratorCompileHarness.ImageReference(library);
        var consumer = GeneratorCompileHarness.Compile(
            "Consumer", "namespace Consumer { public sealed class Host; }",
            [.. GeneratorCompileHarness.ShippedReferences(), reference]);

        var outcome = Run(consumer, Json("stj"));

        Assert.NotEmpty(Run(library).Diagnostics);
        Assert.Empty(outcome.Result.GeneratedTrees);
        Assert.Empty(outcome.Diagnostics);
    }

    [Fact(DisplayName = "[APIL-236 AC4] a marker whose attribute a referenced assembly declares is read")]
    public void A_marker_declared_in_a_reference_is_read()
    {
        var markers = GeneratorCompileHarness.Compile(
            "ProtocolMarkers", Markers, GeneratorCompileHarness.ShippedReferences());
        var consumer = GeneratorCompileHarness.Compile(
            "Consumer", Unverbed,
            [.. GeneratorCompileHarness.ShippedReferences(), GeneratorCompileHarness.ImageReference(markers)]);

        Assert.Equal(
            ["APILITE069 Shop.OrdersController.Reset cannot be carried by gRPC: " + NoVerb],
            Messages(Run(consumer)));
    }

    [Fact(DisplayName = "[APIL-236 803 FULL round 3] the silence check takes one semantic model for a tree")]
    [Trait("Review", "APIL-236 FULL 3")]
    public void Protocol_silence_check_reuses_the_semantic_model_of_a_tree()
    {
        var members = string.Join("\n", Enumerable.Range(0, 1000).Select(i =>
            $"[Get(\"{i}\")] public Task Read{i}() => Task.CompletedTask;"));
        var compilation = Compile(Orders(members));

        bool OncePerTree() => MarksWithOneModelPerTree(compilation);
        Func<bool> actual = () => ProtocolGenerator.Marks(compilation);

        for (var i = 0; i < 3; i++)
        {
            Allocated(actual);
            Allocated(OncePerTree);
        }

        var baseline = Enumerable.Range(0, 5).Min(_ => Allocated(OncePerTree));
        var observed = Enumerable.Range(0, 5).Min(_ => Allocated(actual));

        Assert.True(observed <= baseline * 2,
            $"Marks allocated {observed} bytes against {baseline} bytes with one model per tree.");
    }

    private static bool MarksWithOneModelPerTree(Compilation compilation) =>
        compilation.SyntaxTrees.Any(tree =>
        {
            SemanticModel? model = null;
            return tree.GetRoot()
                .DescendantNodes(static n =>
                    n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax
                        or TypeDeclarationSyntax)
                .OfType<MethodDeclarationSyntax>()
                .Where(static method => method.AttributeLists.Count > 0)
                .Any(method =>
                {
                    model ??= compilation.GetSemanticModel(tree);
                    return model.GetDeclaredSymbol(method)!.GetAttributes()
                        .Any(a => a.MetadataClassName() is
                            ProtocolGenerator.GrpcMarker or ProtocolGenerator.SoapMarker);
                });
        });

    private static long Allocated(Func<bool> scan)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var found = scan();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(found);
        return bytes;
    }
}
