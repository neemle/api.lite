using F = PackCheck.MaterializedToolCheck;

namespace PackCheck;

// The self-test of MaterializedToolCheck (APIL-60): the generated text of the tool, and each way a check that reads
// text could be satisfied by something else. A sample is a text with the catalogue entries, the wrapper body, a helper
// and the text around them made by the case. An accepted sample has no fault; a planted one has exactly one, the one it
// is planted for, so a sample that is refused for a second reason, or for another one, is a defect of the check. Every
// planted sample is really broken: it holds the defect its name says and nothing else is wrong with it.
internal static class MaterializedToolPlants
{
    private const string Argument = "new(\"added\", \"string\", false, null, false, null)";

    private const string Statements =
        "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n"
        + "var __o = await c.Pick(new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1));";

    private const string Shape = "new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1)";

    private const string Read = "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n";

    private static readonly string PickEntry = Entry("materialized.pick", Argument);

    private static readonly string CatalogueHead =
        "private static IReadOnlyList<global::Neemle.ApiLite.McpToolSpec> GeneratedCatalogue() => "
        + "new global::Neemle.ApiLite.McpToolSpec[]\n{\n";

    private sealed record Case(string Name, string Text, string? Fault);

    // The parts of a sample a case changes: the catalogue entries (or the whole catalogue), the body of the wrapper (or
    // the whole wrapper), another tool's wrapper, the header of the type, text before the type, text after the
    // wrappers inside it and text after the type.
    private sealed record Parts
    {
        internal string? Entries { get; init; }

        internal string? Catalogue { get; init; }

        internal string Pick { get; init; } = Statements;

        internal string Other { get; init; } = "";

        internal string? Wrapper { get; init; }

        internal string Before { get; init; } = "";

        internal string After { get; init; } = "";

        internal string Outside { get; init; } = "";

        internal string Type { get; init; } = "internal static class Tools";
    }

    internal static void SelfTest(List<string> failures)
    {
        var bad = new List<string>();
        var cases = Cases();
        foreach (var (name, text, fault) in cases)
        {
            var found = F.Faults(text);
            var expected = fault is null ? new List<string>() : [fault];
            if (!found.SequenceEqual(expected))
                bad.Add($"MCP_SELF_TEST {name}: expected [{string.Join(" | ", expected)}], found "
                    + $"[{string.Join(" | ", found)}]");
        }

        failures.AddRange(bad);
        if (bad.Count == 0)
        {
            var accepted = cases.Count(c => c.Fault is null);
            Console.WriteLine($"  materialized tool check self-test: {accepted} texts accepted, "
                + $"{cases.Length - accepted} planted samples refused for their own reason");
        }
    }

    static Case[] Cases() =>
    [
        .. Accepted(), .. Unreadable(), .. WrapperShape(), .. WrapperHome(), .. Reassignments(), .. PickCall(),
        .. PickPlace(), .. Catalogue(), .. CatalogueHome(), .. CatalogueEntry(), .. ArgumentName(), .. EntryForm(),
    ];

    static Case[] Accepted() =>
    [
        new("the generated text", Sample(), null),
        new("the same text with every call broken over lines",
            Sample().Replace(", ", ",\n    ").Replace("(", "(\n "), null),
        new("braces and quotes in strings inside the wrapper",
            Sample(new() { Pick = "var s = \"}{ \\\" \";\n" + Statements }), null),
        new("a comment inside the wrapper", Sample(new() { Pick = "// }\n" + Statements + "\n/* { */" }), null),
        new("the type nested in a namespace", "namespace N\n{\n" + Sample() + "\n}\n", null),
        new("a type with a primary constructor", Sample(new() { Type = "internal sealed class Tools(int x)" }), null),
        new("the return type spelled in full", Sample().Replace("async Task<string> MaterializedPickTool",
            "async global::System.Threading.Tasks.Task<string> MaterializedPickTool"), null),
        new("#nullable and #pragma directives", Sample(new()
            {
                Before = "#nullable enable\n#pragma warning disable X\n",
                Pick = "#pragma warning disable Y\n" + Statements,
            }), null),
        new("a call of the wrapper by name elsewhere",
            Sample(new() { Other = "var r = await MaterializedPickTool(__sp);" }), null),
    ];

    // Text the check does not read: it refuses it whole or in the catalogue and the wrapper.
    static Case[] Unreadable() =>
    [
        new("an #if in the wrapper",
            Sample(new() { Pick = "#if NEVER\n" + Statements + "\n#else\nvar __k0 = 1;\n#endif" }), F.DirectiveFault),
        new("an #if after a form feed", Sample(new() { Pick = "\f#if NEVER\n" + Statements + "\n#endif" }),
            F.DirectiveFault),
        new("a #line directive", Sample(new() { Pick = "#line 7\n" + Statements }), F.DirectiveFault),
        new("a #define directive", Sample(new() { Before = "#define NEVER\n" }), F.DirectiveFault),
        new("a #region directive", Sample(new() { Pick = "#region r\n" + Statements + "\n#endregion" }),
            F.DirectiveFault),
        new("a string that never ends", Sample(new() { Pick = Statements + "\nvar s = \"never ends;" }),
            F.MalformedFault),
        new("a block comment that never ends", Sample(new() { Pick = Statements + "\n/* never ends" }),
            F.MalformedFault),
        new("a char literal that never ends", Sample(new() { After = "var c = 'x;" }), F.MalformedFault),
        new("a verbatim identifier in the catalogue", Sample(new()
            { Entries = Entry("materialized.pick", Argument) + ",\n@other" }), F.UnmodelledFault),
        new("an interpolated string in the catalogue", Sample(new()
            { Entries = Entry("materialized.pick", Argument) + ",\n$\"{x}\"" }), F.UnmodelledFault),
        Between("the read local is overwritten by a verbatim identifier", "@__k1 = null;",
            F.UnmodelledFault),
        Between("the read local is overwritten inside an interpolated string", "var s = $\"{__k1 = null}\";",
            F.UnmodelledFault),
    ];

    static Case[] WrapperShape() =>
    [
        new("the statements in another tool's wrapper", Sample(new() { Pick = "", Other = Statements }),
            F.NoRead),
        new("the statements in a helper after a broken wrapper",
            Sample(new() { Pick = "", After = Helper(Statements) }), F.NoRead),
        new("the statements inside a raw string",
            Sample(new() { Pick = "var s = \"\"\"\n" + Statements + "\n\"\"\";" }), F.NoRead),
        new("the statements inside a comment", Sample(new() { Pick = "// " + Statements.Replace("\n", "\n// ") }),
            F.NoRead),
        new("the read in an inner block",
            Sample(new() { Pick = "{\n" + Read + "}\nvar __o = await c.Pick(" + Shape + ");" }), F.NoRead),
        new("a wrapper that exists only in a comment", Sample(new()
            { Wrapper = "// " + Wrapper(Statements).TrimEnd().Replace("\n", "\n// ") + "\n" }),
            F.NoWrapper),
        new("no wrapper at all", Sample().Replace("MaterializedPickTool", "NothingTool"), F.NoWrapper),
        new("a wrapper that returns another type", Sample().Replace("Task<string> MaterializedPickTool",
            "Task<int> MaterializedPickTool"), F.NoWrapper),
    ];

    // Where the wrapper is declared, how often, and what it looks like.
    static Case[] WrapperHome() =>
    [
        new("the wrapper declared twice", Sample(new() { After = Wrapper(Statements) }), F.TwoWrappers),
        new("the wrapper declared again with another return type", Sample(new()
            { After = "static async Task<int> MaterializedPickTool(IServiceProvider __sp)\n{\n}\n" }),
            F.TwoWrappers),
        new("the wrapper a local function of another method",
            Sample(new() { Wrapper = "", Other = Wrapper(Statements) }), F.NotAMember),
        new("the wrapper outside every type", Sample(new() { Wrapper = "", Outside = Wrapper(Statements) }),
            F.NotAMember),
        new("an expression-bodied wrapper followed by a method with the statements", Sample(new()
            {
                Wrapper = "static async Task<string> MaterializedPickTool(IServiceProvider __sp) => Run();\n",
                Other = Statements,
            }), F.NoBlockBody),
    ];

    // Each sample is the statements with one more line between the read and the call: the only fault is that line.
    static Case[] Reassignments() =>
    [
        Between("the read local is overwritten before the call", "__k1 = null;", F.Reassigned),
        Between("the read local is appended to before the call", "__k1 += \"x\";", F.Reassigned),
        Between("the read local is filled by ??= before the call", "__k1 ??= \"x\";", F.Reassigned),
        Between("the read local is handed on as an out argument", "Fill(out __k1);", F.Reassigned),
        Between("the read local is handed on as a ref argument", "Fill(ref __k1);", F.Reassigned),
        Between("the read local is stepped before the call", "__k1++;", F.Reassigned),
        Between("the read local is stepped down before the call", "--__k1;", F.Reassigned),
        Between("a second local of the same name in an inner block", "{ var __k1 = \"x\"; }",
            F.Reassigned),
        Between("the read local is a target of a deconstruction", "(__x, __k1) = (1, 2);",
            F.LocalReused),
        Between("the read local is used again before the call", "Log(__k1);", F.LocalReused),
        Between("the read local is used in a lambda before the call", "var f = () => __k1;",
            F.LocalReused),
    ];

    static Case Between(string name, string line, string fault) =>
        new(name, Sample(new() { Pick = Statements.Replace("var __o", line + "\nvar __o") }), fault);

    static Case[] PickCall() =>
    [
        new("the read local is not the constructor argument",
            Sample(new() { Pick = Statements.Replace("__b0, __k1", "__b0, __k9") }), F.NotHanded),
        new("the local is the first constructor argument",
            Sample(new() { Pick = Statements.Replace("__b0, __k1", "__k1, __b0") }), F.NotHanded),
        new("no call of Pick", Sample(new() { Pick = Read }), F.NotHanded),
        new("Pick called before the read",
            Sample(new() { Pick = "var __o = await c.Pick(" + Shape + ");\n" + Read }), F.NotHanded),
        new("the constructor is wrapped in another call", Sample(new()
            { Pick = Statements.Replace("c.Pick(" + Shape + ")", "c.Pick(Wrap(" + Shape + "))") }),
            F.NotConstructor),
        new("Pick takes a second argument", Sample(new()
            { Pick = Statements.Replace("c.Pick(" + Shape + ")", "c.Pick(" + Shape + ", 1)") }),
            F.NotConstructor),
        new("the constructor has a member called on it", Sample(new()
            { Pick = Statements.Replace("c.Pick(" + Shape + ")", "c.Pick(" + Shape + ".Other())") }),
            F.NotConstructor),
        new("Pick is called twice",
            Sample(new() { Pick = Statements + "\nvar __p = await c.Pick(" + Shape + ");" }),
            F.NotConstructor),
    ];

    // Where the only call of Pick stands: it must be a top-level statement.
    static Case[] PickPlace() =>
    [
        new("Pick is called by conditional access",
            Sample(new() { Pick = Statements.Replace("c.Pick(", "c?.Pick(") }), F.PickNested),
        new("Pick is called in a lambda",
            Sample(new() { Pick = Read + "var f = () => c.Pick(" + Shape + ");" }), F.PickNested),
        new("Pick is called in a local function with an expression body", Sample(new()
            { Pick = Read + "async Task<string> F() => c.Pick(" + Shape + ");" }), F.PickNested),
        new("Pick is called in a local function with a block body", Sample(new()
            { Pick = Read + "async Task<string> F() { return await c.Pick(" + Shape + "); }" }),
            F.PickNested),
        new("Pick is called in an inner block",
            Sample(new() { Pick = Read + "{ var __o = await c.Pick(" + Shape + "); }" }), F.PickNested),
    ];

    static Case[] Catalogue() =>
    [
        new("a catalogue array that is not the catalogue method", Sample(new()
            {
                Catalogue = "static readonly object Entries = new global::Neemle.ApiLite.McpToolSpec[]\n{\n"
                    + Entry("materialized.pick", Argument) + "\n};\n",
            }), F.NoCatalogue),
        new("a detached array with the argument beside a catalogue without it", Sample(new()
            {
                Entries = Entry("materialized.pick", ""),
                Before = "static readonly object Detached = new global::Neemle.ApiLite.McpToolSpec[] { "
                    + Entry("materialized.pick", Argument) + " };\n",
            }), F.ArgumentMissing),
        new("two catalogue methods", Sample(new() { After = CatalogueHead + PickEntry + "\n};\n" }), F.NoCatalogue),
        new("a call on the catalogue array", Sample(new()
            { Catalogue = CatalogueHead + Entry("materialized.pick", Argument) + "\n}.Take(0).ToArray();\n" }),
            F.NoCatalogue),
    ];

    // Where the catalogue is declared and how many entries of the tool it holds.
    static Case[] CatalogueHome() =>
    [
        new("the catalogue in the body of a method", Sample(new()
            {
                Catalogue = "static void Local()\n{\n" + CatalogueHead + PickEntry + "\n};\n}\n",
            }), F.NoCatalogue),
        new("the catalogue outside every type", Sample(new()
            { Catalogue = "", Outside = CatalogueHead + Entry("materialized.pick", Argument) + "\n};\n" }),
            F.NoCatalogue),
        new("duplicate entries of the tool, one with the argument", Sample(new()
            { Entries = Entry("materialized.pick", "") + ",\n" + Entry("materialized.pick", Argument) }),
            F.EntryCount),
        new("duplicate entries of the tool, both with the argument", Sample(new()
            { Entries = Entry("materialized.pick", Argument) + ",\n" + Entry("materialized.pick", Argument) }),
            F.EntryCount),
        new("no entry of the tool", Sample(new() { Entries = Entry("other.tool", Argument) }),
            F.EntryCount),
    ];

    static Case[] CatalogueEntry() =>
    [
        new("the argument listed under another tool", Sample(new()
            { Entries = Entry("materialized.pick", "") + ",\n" + Entry("other.tool", Argument) }),
            F.ArgumentMissing),
        new("a commented-out argument", Sample(new() { Entries = Entry("materialized.pick", "// " + Argument + "\n") }),
            F.ArgumentMissing),
        new("the argument inside the text of another argument", Sample(new()
            {
                Entries = Entry("materialized.pick",
                    "new(\"x\", \"string\", false, \"" + Argument.Replace("\"", "\\\"") + "\", false, null)"),
            }), F.ArgumentMissing),
        new("the argument nested in another argument's initializer", Sample(new()
            {
                Entries = Entry("materialized.pick",
                    "new(\"x\", \"string\", false, null, false, new global::X[] { " + Argument + " })"),
            }), F.ArgumentMissing),
        new("the argument listed twice",
            Sample(new() { Entries = Entry("materialized.pick", Argument + ", " + Argument) }), F.ArgumentMissing),
    ];

    // The argument named added: once, with the expected specification, spelled plainly.
    static Case[] ArgumentName() =>
    [
        new("two arguments of one name with different specifications", Sample(new()
            {
                Entries = Entry("materialized.pick",
                    Argument + ", new(\"added\", \"number\", true, null, false, null)"),
            }), F.ArgumentMissing),
        new("the argument name spelled with an escape", Sample(new()
            { Entries = Entry("materialized.pick", "new(\"\\u0061dded\", \"string\", false, null, false, null)") }),
            F.ArgumentMissing),
        new("the argument spelled with an explicit constructor", Sample(new()
            {
                Entries = Entry("materialized.pick",
                    "new global::Neemle.ApiLite.McpToolArgumentSpec(\"added\", \"string\", false, null, false, null)"),
            }), F.ArgumentMissing),
        new("an initializer with the argument that is called on", Sample(new()
            {
                Entries = EntryWith("new global::Neemle.ApiLite.McpToolArgumentSpec[] { " + Argument
                    + " }.Where(_ => false).ToArray()"),
            }), F.ArgumentMissing),
        new("an entry of the tool in a comment", Sample(new()
            {
                Entries = Entry("materialized.pick", ""),
                Before = "// " + Entry("materialized.pick", Argument) + "\n",
            }), F.ArgumentMissing),
    ];

    // Entries and arguments that are not exactly new("plain name", ...) are refused, not read.
    static Case[] EntryForm() =>
    [
        new("a duplicate entry spelled with an explicit constructor", Sample(new()
            {
                Entries = Entry("materialized.pick", Argument) + ",\nnew global::Neemle.ApiLite.McpToolSpec("
                    + "\"materialized.pick\", \"x\", null, null)",
            }), F.EntryForm),
        new("a duplicate entry whose name is spelled with an escape", Sample(new()
            {
                Entries = Entry("materialized.pick", Argument) + ",\n"
                    + Entry("materialized\\u002epick", Argument),
            }), F.EntryForm),
    ];

    static string Entry(string tool, string arguments) =>
        $"new(\"{tool}\", \"pick one\", new global::Neemle.ApiLite.McpToolArgumentSpec[] {{ {arguments} }}, null)";

    static string EntryWith(string argumentList) => $"new(\"materialized.pick\", \"pick one\", {argumentList}, null)";

    static string Wrapper(string body) =>
        "static async Task<string> MaterializedPickTool(IServiceProvider __sp)\n{\n" + body + "\n}\n";

    static string Helper(string body) => "static void Helper()\n{\n" + body + "\n}\n";

    // The generated text: a type with the catalogue, the wrapper of the tool and another tool's wrapper, as the parts
    // of the case say.
    static string Sample(Parts? parts = null)
    {
        var p = parts ?? new Parts();
        var entries = p.Entries ?? Entry("materialized.pick", Argument) + ",\n" + Entry("other.tool", "");
        return "// <auto-generated/>\n" + p.Before + p.Type + "\n{\n"
            + (p.Catalogue ?? CatalogueHead + entries + "\n};\n")
            + (p.Wrapper ?? Wrapper(p.Pick))
            + "static async Task<string> OtherTool(IServiceProvider __sp)\n{\n" + p.Other + "\n}\n" + p.After
            + "}\n" + p.Outside;
    }
}
