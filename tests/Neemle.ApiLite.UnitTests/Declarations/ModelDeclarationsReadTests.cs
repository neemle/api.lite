using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelDeclarationsReadTests
{
    [Fact(DisplayName = "the four attribute kinds read into one record, models in declaration order")]
    public void The_four_kinds_read_into_one_record()
    {
        var declared = DeclarationFixture.Read(DeclarationFixture.Everything);

        Assert.Empty(declared.Problems);
        Assert.Equal(["orgId", "projectId", "jobId"], DeclarationFixture.Tokens(declared));
        Assert.Equal(new ModelDeclaration(
            "orgId", "global::System.Guid", "global::HostAccess", null,
            new ModelMethods("OrgReach", null, "OrgPermission", "OrgResolve")), declared.Models[0]);
        Assert.Equal(new ModelDeclaration(
            "projectId", "global::System.Guid", "global::HostAccess", "orgId",
            new ModelMethods("ProjectReach", "OrgOfProject", null, null)), declared.Models[1]);
        Assert.Equal("projectId", declared.Models[2].Parent);
        Assert.Equal(
            [new GateDeclaration("EditGateAttribute", "projectId", "ProjectEdit", false),
                new GateDeclaration("NamedGateAttribute", "projectId", "ProjectEditNamed", true)],
            declared.Gates);
        Assert.Equal(new FactsDeclaration("global::RequestScope"), declared.Facts);
        Assert.Equal("global::DenialSink", declared.Audit!.Service);
        Assert.Equal("Record", declared.Audit.Method);
    }

    [Fact(DisplayName = "the models of several files keep the order of the files and of the attributes")]
    public void Models_of_several_files_keep_their_order()
    {
        const string first = """
            [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(HostAccess))]
            [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(HostAccess))]
            """;
        const string second = """
            [assembly: ApiLiteModel("projectId", typeof(Guid), typeof(HostAccess))]
            """;

        var declared = ModelDeclarations.Read(DeclarationFixture.Compile([first, second]));

        Assert.Equal(["orgId", "jobId", "projectId"], DeclarationFixture.Tokens(declared));
        Assert.Empty(declared.Problems);
    }

    [Fact(DisplayName = "the same compilation read twice yields equal records, and a changed declaration does not")]
    public void The_same_compilation_reads_equal()
    {
        var compilation = DeclarationFixture.Compile(DeclarationFixture.Everything);

        var first = ModelDeclarations.Read(compilation);
        var second = ModelDeclarations.Read(compilation);
        var changed = DeclarationFixture.Read(DeclarationFixture.Everything.Replace("\"jobId\"", "\"taskId\""));

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, changed);
    }

    [Fact(DisplayName = "a compilation with no declaration yields the empty record and no diagnostic")]
    public void No_declaration_yields_the_empty_record()
    {
        var declared = DeclarationFixture.Read("");

        Assert.Equal(ModelDeclarations.Empty, declared);
        Assert.Empty(declared.Models);
        Assert.Empty(declared.Gates);
        Assert.Null(declared.Facts);
        Assert.Null(declared.Audit);
        Assert.Empty(DeclarationDiagnostics.ToDiagnostics(declared));
    }

    [Fact(DisplayName = "a declaration whose type argument or token is unusable yields no model and no crash")]
    public void An_unusable_declaration_yields_no_model()
    {
        const string text = """
            [assembly: ApiLiteModel("orgId", typeof(Missing), typeof(HostAccess))]
            [assembly: ApiLiteModel("projectId", typeof(Guid), typeof(Missing))]
            [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(Guid[]))]
            [assembly: ApiLiteModel("fine", typeof(Guid), typeof(HostAccess))]
            """;

        var declared = DeclarationFixture.Read(text);

        Assert.Equal(["fine"], DeclarationFixture.Tokens(declared));
        Assert.Empty(declared.Problems);
    }

    [Fact(DisplayName = "root-of walks the Parent chain to the model that has none")]
    public void Root_of_walks_the_chain()
    {
        var declared = DeclarationFixture.Read(DeclarationFixture.Models);

        Assert.Equal("orgId", declared.RootOf("orgId")!.Token);
        Assert.Equal("orgId", declared.RootOf("projectId")!.Token);
        Assert.Equal("orgId", declared.RootOf("jobId")!.Token);
        Assert.Null(declared.RootOf("nope"));
        Assert.Equal("projectId", declared.Find("projectId")!.Token);
        Assert.Null(declared.Find("nope"));
    }

    [Fact(DisplayName = "root-of answers null for a record whose chain loops or leaves the record")]
    public void Root_of_answers_null_for_a_broken_chain()
    {
        var methods = new ModelMethods(null, null, null, null);
        var looping = new ModelDeclarations(
            [new ModelDeclaration("a", "T", "S", "b", methods), new ModelDeclaration("b", "T", "S", "a", methods)],
            [], null, null, []);
        var dangling = new ModelDeclarations(
            [new ModelDeclaration("a", "T", "S", "missing", methods)], [], null, null, []);

        Assert.Null(looping.RootOf("a"));
        Assert.Null(dangling.RootOf("a"));
    }

    [Fact(DisplayName = "the declaration provider caches an unchanged read and holds no symbol")]
    public void The_provider_caches_and_holds_no_symbol()
    {
        var compilation = DeclarationFixture.Compile(DeclarationFixture.Everything);
        var driver = PipelineFixture.Driver(new DeclarationProbeGenerator(), BuildProperties.None)
            .RunGenerators(compilation);
        var first = PipelineFixture.Read(driver, DeclarationProvider.Step);
        driver = driver.RunGenerators(compilation);
        var again = PipelineFixture.Read(driver, DeclarationProvider.Step);
        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));
        var edited = PipelineFixture.Read(driver, DeclarationProvider.Step);

        Assert.Equal(IncrementalStepRunReason.New, Assert.Single(first).Reason);
        Assert.Equal(IncrementalStepRunReason.Cached, Assert.Single(again).Reason);
        Assert.Equal(IncrementalStepRunReason.Unchanged, Assert.Single(edited).Reason);
        Assert.All(first, f => Assert.Null(PipelineFixture.Retained(f.Value)));
    }
}
