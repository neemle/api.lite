using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-178 (QA finding F5): a host that declares its catalogue field twice is a program the compiler rejects (CS0102),
// but the generator is run on it all the same, on every keystroke of an IDE, and says what is wrong in ITS words: that
// the host declares the field more than once. Reading the first of two fields and blaming its initializer instead
// would point at the wrong thing.
[Trait("Layer", "Unit")]
public sealed class McpToolDuplicateCatalogueFieldTests
{
    private const string Record = McpHostSource.ArgBareLine;

    private const string Field =
        "private static readonly (string Name, string Desc, Arg[] Args)[] Tools =\n"
        + "{ (\"thing.read\", \"hand-written\", [new Arg(\"id\", \"string\", true)]) };\n";

    private static readonly GeneratorCompileHarness.Uncompilable RepeatedField = new(
        "the catalogue field is declared more than once",
        "CS0102 The type 'FixtureHost' already contains a definition for 'Tools'");

    private static Diagnostic[] Reported(string tools)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpCatalogueDuplicate", NoModel(Source(Named(("Description", null)), "Guid id", tools: tools)),
            GeneratorCompileHarness.FrameworkReferences(), doesNotCompile: RepeatedField);
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))];
    }

    [Theory(DisplayName = "a catalogue field declared more than once is refused as such, naming how many")]
    [InlineData(2)]
    [InlineData(3)]
    public void A_duplicated_field_is_refused_by_its_count(int count)
    {
        var reported = Assert.Single(Reported(Record + string.Concat(Enumerable.Repeat(Field, count))));

        Assert.Equal("APILITE009", reported.Id);
        Assert.Contains($"the host declares {count} field(s) named 'Tools' where exactly one is required",
            reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a catalogue field declared once is read, and no field at all is a legal state")]
    public void One_field_and_no_field_are_not_refused_by_count()
    {
        Assert.Empty(Reported(Record + Field));
        Assert.DoesNotContain(Reported(""), d => d.GetMessage().Contains("field(s) named", StringComparison.Ordinal));
    }
}
