using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the ways a hand-written argument catalogue is read, and the ways one entry of it
// stops being readable. The catalogue is the host's static Tools field; an argument in it is a constructor call or a
// call of a factory whose body is one constructor call, and everything the generator must know of it (name, type,
// required) has to be a constant it can read through the declaration. Each row is ONE argument that is not, and the
// refusal APILITE009 names it; the accepted rows are the forms the generator must follow all the way through.
[Trait("Layer", "Unit")]
public sealed class McpToolCatalogueArmTests
{
    private const string Record = McpHostSource.ArgBareLine;

    private const string Typed = "private static readonly (string Name, string Desc, Arg[] Args)[] Tools =\n";

    private const string Req = "private static Arg Req(string n) => new Arg(n, \"string\", true);\n";

    private const string Kind = "private static string Kind() => \"string\";\n";

    private const string Flag = "private static bool Flag() => true;\n";

    private const string Initialized = """
        private sealed class Arg
        {
            public string Name { get; set; } = "";
            public string Type { get; set; } = "";
            public bool Required { get; set; }
        }

        """;

    private static string Entry(string args, string members = "", string record = Record, string typed = Typed) =>
        record + typed + "{ (\"thing.read\", \"hand-written\", [" + args + "]) };\n" + members;

    private static readonly GeneratorCompileHarness.Uncompilable UnresolvedConstructor = new(
        "two rows call a constructor the compiler cannot resolve",
        "CS7036 There is no argument given that corresponds to the required parameter 'Type' of 'FixtureHost.Arg.Arg(");

    // The tolerant run: a few rows are sources the compiler itself rejects, which the generator must read without
    // throwing, since an IDE runs it on every keystroke.
    private static Diagnostic[] Reported(string tools)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpCatalogueArm", NoModel(Source(Named(("Description", null)), "Guid id", tools: tools)),
            GeneratorCompileHarness.FrameworkReferences(), doesNotCompile: UnresolvedConstructor);
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))];
    }

    private static void Refused(string tools)
    {
        var reported = Assert.Single(Reported(tools));
        Assert.Equal("APILITE009", reported.Id);
        Assert.Contains("declares an argument this generator cannot read", reported.GetMessage(),
            StringComparison.Ordinal);
    }

    public static TheoryData<string, string> Unreadable_arguments => new()
    {
        { "a call that is no method, such as nameof",
            "private static readonly (string Name, string Desc, object[] Args)[] Tools =\n"
            + "{ (\"thing.read\", \"d\", [nameof(Tools)]) };" },
        { "a call of a method that has no source", Entry("System.Activator.CreateInstance<Arg>()") },
        { "a factory whose Required is a parameter",
            Entry("Opt(\"id\", true)", "private static Arg Opt(string n, bool f) => new Arg(n, \"string\", f);") },
        { "a factory whose Type is a parameter",
            Entry("Kind(\"id\", \"string\")", "private static Arg Kind(string n, string t) => new Arg(n, t, true);") },
        { "a factory whose Name is a literal",
            Entry("Lit()", "private static Arg Lit() => new Arg(\"id\", \"string\", true);") },
        { "a factory whose Name is no parameter of it",
            Entry("Fx(\"id\")", "private const string Fixed = \"id\";\n"
                + "private static Arg Fx(string n) => new Arg(Fixed, \"string\", true);") },
        { "a call that spells more arguments than the factory declares",
            Entry("Many(\"id\", \"a\", \"b\")",
                "private static Arg Many(string n, params string[] rest) => new Arg(n, \"string\", true);") },
        { "a call whose name is no constant", Entry("Req(Name())", Req + "private static string Name() => \"id\";") },
        { "a constructor call with more arguments than the record declares",
            Entry("new Arg(\"id\", \"string\", true, \"x\", \"y\")", record:
                "private sealed record Arg(string Name, string Type, bool Required, params string[] Hints);\n") },
        { "a record with no member named Name",
            Entry("new Arg(\"id\", \"string\", true)", record:
                "private sealed record Arg(string Label, string Type, bool Required);\n") },
        { "a constructor call the compiler cannot resolve", Entry("new Arg(\"only\")") },
        { "a factory whose constructor call the compiler cannot resolve",
            Entry("Bad()", "private static Arg Bad() => new Arg(\"only\");") },
        { "a Type that is no constant", Entry("new Arg(\"id\", Kind(), true)", Kind) },
        { "a Required that is no constant", Entry("new Arg(\"id\", \"string\", Flag())", Flag) },
        { "a constructor call written with an initializer and no arguments",
            Entry("new Arg { Name = \"id\", Type = \"string\", Required = true }", record: Initialized) },
    };

    [Theory(DisplayName = "an argument the generator cannot read as a name, a type and a requiredness is refused")]
    [MemberData(nameof(Unreadable_arguments))]
    public void An_unreadable_argument_is_refused(string label, string tools)
    {
        Refused(tools);
        Assert.NotEmpty(label);
    }

    [Theory(DisplayName = "an argument written through a factory or with named parts is read to the end")]
    [InlineData("Req(\"id\")", Req)]
    [InlineData("new Arg(Name: \"id\", Type: \"string\", Required: true)", "")]
    public void A_readable_argument_is_accepted(string args, string members)
    {
        Assert.Empty(Reported(Entry(args, members)));
    }

    [Fact(DisplayName = "an initializer that is no collection is quoted up to ninety characters and then cut")]
    public void A_long_initializer_is_cut_when_quoted()
    {
        var tools = Record + Typed + "Make(\"" + new string('a', 120) + "\");\n"
            + "private static (string Name, string Desc, Arg[] Args)[] Make(string x) => [];";
        var reported = Assert.Single(Reported(tools));

        Assert.Equal("APILITE009", reported.Id);
        Assert.Contains("is not a readable collection: Make(\"" + new string('a', 84) + "...", reported.GetMessage(),
            StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 85), reported.GetMessage(), StringComparison.Ordinal);
    }
}
