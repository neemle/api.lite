using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): an [McpTool] action that lives in a REFERENCED assembly (a controller library) is
// scanned when that assembly references the assembly of the attribute, and the reader of its returned refusals can
// only read a body the compilation holds as source. Three assemblies: the stubs of the attribute (A), the controller
// library (B, the action's body answers NotFound("gone")) and the consumer with the host (C). Reached once through a
// metadata reference (the action has no syntax at all) and once through a compilation reference (it has syntax, but of
// a tree the compilation of C does not contain). In both the published-refusal check stands down, which is why an
// entry no body spells ("unreachable") is accepted, and in both the tool is generated: the same entry in ONE
// compilation is the build error APILITE007 (McpToolRefusalReaderTests).
[Trait("Layer", "Unit")]
public sealed class McpToolReferencedActionTests
{
    private const string Usings = "using System;\nusing System.Threading.Tasks;\nusing Neemle.ApiLite;\n";
    private const string Namespace = "namespace MatrixFixture";
    private const string HostMarker = "[McpToolHost]";

    private const string Answers = "{ return Neemle.ApiLite.Outcome<Thing>.NotFound(\"gone\"); }";

    private static string Whole(string parameters = "Guid id, string? title", string body = Answers) => NoModel(Source(
        Named(("PublishedRefusals", "new[] { \"unreachable\" }")), parameters, body: body, asynchronous: "async "));

    // The one template cut in three: the stubs, the controller with the types it uses, the host.
    private static (string Stubs, string Library, string Consumer) Cut(string parameters, string body)
    {
        var whole = Whole(parameters, body);
        var fixture = whole.IndexOf(Namespace, StringComparison.Ordinal);
        var host = whole.IndexOf(HostMarker, StringComparison.Ordinal);
        return (whole[..fixture], Usings + whole[fixture..host] + "}\n", Usings + Namespace + "\n{\n" + whole[host..]);
    }

    private static CSharpCompilation Compile(string name, string source, params MetadataReference[] references) =>
        GeneratorCompileHarness.Compile(
            name, source, [.. GeneratorCompileHarness.FrameworkReferences(), .. references]);

    private static MetadataReference AsMetadata(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static void NoErrors(Compilation compilation) =>
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

    private static GeneratorCompileHarness.Outcome RunThree(
        bool compilationReference, string parameters = "Guid id, string? title", string body = Answers)
    {
        var (stubsSource, librarySource, consumerSource) = Cut(parameters, body);
        var stubsReference = AsMetadata(Compile("McpRefStubs", stubsSource));
        var library = Compile("McpRefLibrary", librarySource, stubsReference);
        NoErrors(library);
        var libraryReference = compilationReference ? library.ToMetadataReference() : AsMetadata(library);
        var consumer = Compile("McpRefConsumer", consumerSource, stubsReference, libraryReference);
        NoErrors(consumer);
        return GeneratorCompileHarness.Run(consumer, new McpToolGenerator());
    }

    [Theory(DisplayName = "an action of a referenced assembly is generated, and its refusals are not read without "
                          + "its source")]
    [InlineData(false, "a metadata reference, which keeps no syntax of the action")]
    [InlineData(true, "a compilation reference, whose syntax tree this compilation does not hold")]
    public void A_referenced_action_stands_the_refusal_check_down(bool compilationReference, string label)
    {
        var run = RunThree(compilationReference);

        Assert.Empty(run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)));
        Assert.Contains("thing.read", run.Result.GeneratedTrees.Select(t => t.ToString()).Aggregate(
            "", (all, text) => all + text), StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }

    [Theory(DisplayName = "an action of a referenced assembly whose body returns nothing is no body the refusal check "
                          + "may call unable to answer")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_referenced_action_that_returns_nothing_is_not_judged(bool compilationReference)
    {
        var run = RunThree(compilationReference, body: "{ throw new NotImplementedException(); }");

        Assert.Empty(run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "the same declaration in one compilation is the build error the referenced one stands down")]
    public void The_same_declaration_in_one_compilation_is_refused()
    {
        var reported = Assert.Single(Run(Whole()));

        Assert.Equal("APILITE007", reported.Id);
    }

    [Theory(DisplayName = "[SEC][APIL-199] D2 a checked body of an action in a referenced assembly names the assembly "
                          + "and ends with the library remedy")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_referenced_action_with_a_checked_body_names_its_assembly(bool compilationReference)
    {
        var run = RunThree(compilationReference, "Checked body");

        var message = Assert.Single(run.Diagnostics, d => d.Id == "APILITE030").GetMessage();
        Assert.Contains("of action 'Read (assembly McpRefLibrary_", message, StringComparison.Ordinal);
        Assert.EndsWith("; fix that assembly or remove the reference", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a checked body of an action in a referenced assembly is reported as unchecked, with no "
                          + "place: the compilation holds none of its declaration")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_referenced_action_with_a_checked_body_is_reported_without_a_place(bool compilationReference)
    {
        var run = RunThree(compilationReference, "Checked body");

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE030");
        Assert.Contains("declared in a referenced assembly", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(Location.None, reported.Location);
    }
}
