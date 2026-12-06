namespace PackCheck;

// The self-test of MaterializedToolCheck (APIL-60): the generated text of the tool, and each way a check that reads
// text could be satisfied by something else. A sample is a text with the catalogue entries, the wrapper body, a helper
// and the text around them made by the case. An accepted sample has no fault; a planted one has exactly one, the one it
// is planted for, so a sample that is refused for a second reason, or for another one, is a defect of the check.
internal static class MaterializedToolPlants
{
    private const string Argument = "new(\"added\", \"string\", false, null, false, null)";

    private const string Statements =
        "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n"
        + "var __o = await c.Pick(new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1));";

    private const string Shape = "new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1)";

    private const string Read = "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n";

    private static readonly string CatalogueHead =
        "private static IReadOnlyList<global::Neemle.ApiLite.McpToolSpec> GeneratedCatalogue() => "
        + "new global::Neemle.ApiLite.McpToolSpec[]\n{\n";

    private sealed record Case(string Name, string Text, string? Fault);

    internal static void SelfTest(List<string> failures)
    {
        var bad = new List<string>();
        var cases = Cases();
        foreach (var (name, text, fault) in cases)
        {
            var found = MaterializedToolCheck.Faults(text);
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
        [.. Accepted(), .. WrapperShape(), .. Reassignments(), .. PickCall(), .. Catalogue(), .. CatalogueEntry()];

    static Case[] Accepted() =>
    [
        new("the generated text", Sample(), null),
        new("the same text with every call broken over lines",
            Sample().Replace(", ", ",\n    ").Replace("(", "(\n "), null),
        new("braces and quotes in strings inside the wrapper",
            Sample(pick: "var s = \"}{ \\\" \";\n" + Statements), null),
        new("a comment inside the wrapper", Sample(pick: "// }\n" + Statements + "\n/* { */"), null),
        new("the wrapper a member of a type", "class Host\n{\n" + Sample() + "\n}\n", null),
    ];

    static Case[] WrapperShape() =>
    [
        new("conditional compilation in the wrapper",
            Sample(pick: "#if NEVER\n" + Statements + "\n#else\nvar __k0 = 1;\n#endif"),
            MaterializedToolCheck.ConditionalFault),
        new("the statements in another tool's wrapper", Sample(pick: "", other: Statements),
            MaterializedToolCheck.NoRead),
        new("the statements in a helper after a broken wrapper", Sample(pick: "", after: Helper(Statements)),
            MaterializedToolCheck.NoRead),
        new("the statements inside a raw string", Sample(pick: "var s = \"\"\"\n" + Statements + "\n\"\"\";"),
            MaterializedToolCheck.NoRead),
        new("the statements inside a comment", Sample(pick: "// " + Statements.Replace("\n", "\n// ")),
            MaterializedToolCheck.NoRead),
        new("the read in an inner block", Sample(pick: "{\n" + Read + "}\nvar __o = await c.Pick(" + Shape + ");"),
            MaterializedToolCheck.NoRead),
        new("a wrapper that exists only in a comment",
            Sample(wrapper: "// " + Wrapper(Statements).TrimEnd().Replace("\n", "\n// ") + "\n"),
            MaterializedToolCheck.NoWrapper),
        new("no wrapper at all", Sample().Replace("MaterializedPickTool", "NothingTool"),
            MaterializedToolCheck.NoWrapper),
        new("the wrapper declared twice", Sample(after: Wrapper(Statements)), MaterializedToolCheck.TwoWrappers),
        new("the wrapper a local function of another method", Sample(wrapper: "", other: Wrapper(Statements)),
            MaterializedToolCheck.NotAMember),
        new("an expression-bodied wrapper followed by a method with the statements",
            Sample(wrapper: "static async Task<string> MaterializedPickTool(IServiceProvider __sp) => Run();\n",
                other: Statements), MaterializedToolCheck.NoBlockBody),
    ];

    // Each sample is the statements with one more line between the read and the call: the only fault is that line.
    static Case[] Reassignments() =>
    [
        Between("the read local is overwritten before the call", "__k1 = null;", MaterializedToolCheck.Reassigned),
        Between("the read local is appended to before the call", "__k1 += \"x\";", MaterializedToolCheck.Reassigned),
        Between("the read local is filled by ??= before the call", "__k1 ??= \"x\";", MaterializedToolCheck.Reassigned),
        Between("the read local is handed on as an out argument", "Fill(out __k1);", MaterializedToolCheck.Reassigned),
        Between("the read local is handed on as a ref argument", "Fill(ref __k1);", MaterializedToolCheck.Reassigned),
        Between("the read local is stepped before the call", "__k1++;", MaterializedToolCheck.Reassigned),
        Between("the read local is stepped down before the call", "--__k1;", MaterializedToolCheck.Reassigned),
        Between("a second local of the same name in an inner block", "{ var __k1 = \"x\"; }",
            MaterializedToolCheck.Reassigned),
        Between("the read local is used again before the call", "Log(__k1);", MaterializedToolCheck.LocalReused),
        Between("the read local is used in a lambda before the call", "var f = () => __k1;",
            MaterializedToolCheck.LocalReused),
    ];

    static Case Between(string name, string line, string fault) =>
        new(name, Sample(pick: Statements.Replace("var __o", line + "\nvar __o")), fault);

    static Case[] PickCall() =>
    [
        new("the read local is not the constructor argument",
            Sample(pick: Statements.Replace("__b0, __k1", "__b0, __k9")), MaterializedToolCheck.NotHanded),
        new("the local is the first constructor argument", Sample(pick: Statements.Replace("__b0, __k1", "__k1, __b0")),
            MaterializedToolCheck.NotHanded),
        new("no call of Pick", Sample(pick: Read), MaterializedToolCheck.NotHanded),
        new("the constructor is wrapped in another call", Sample(pick: Statements.Replace(
            "c.Pick(" + Shape + ")", "c.Pick(Wrap(" + Shape + "))")), MaterializedToolCheck.NotConstructor),
        new("Pick takes a second argument", Sample(pick: Statements.Replace(
            "c.Pick(" + Shape + ")", "c.Pick(" + Shape + ", 1)")), MaterializedToolCheck.NotConstructor),
        new("the constructor has a member called on it", Sample(pick: Statements.Replace(
            "c.Pick(" + Shape + ")", "c.Pick(" + Shape + ".Other())")), MaterializedToolCheck.NotConstructor),
        new("Pick is called twice", Sample(pick: Statements + "\nvar __p = await c.Pick(" + Shape + ");"),
            MaterializedToolCheck.NotConstructor),
    ];

    static Case[] Catalogue() =>
    [
        new("a catalogue array that is not the catalogue method", Sample(
            catalogue: "static readonly object Entries = new global::Neemle.ApiLite.McpToolSpec[]\n{\n"
                + Entry("materialized.pick", Argument) + "\n};\n"), MaterializedToolCheck.NoCatalogue),
        new("a detached array with the argument beside a catalogue without it", Sample(
            entries: Entry("materialized.pick", ""),
            before: "static readonly object Detached = new global::Neemle.ApiLite.McpToolSpec[] { "
                + Entry("materialized.pick", Argument) + " };\n"), MaterializedToolCheck.ArgumentMissing),
        new("two catalogue methods", Sample(after: CatalogueHead + Entry("materialized.pick", Argument) + "\n};\n"),
            MaterializedToolCheck.NoCatalogue),
        new("a call on the catalogue array", Sample(catalogue: CatalogueHead + Entry("materialized.pick", Argument)
            + "\n}.Take(0).ToArray();\n"), MaterializedToolCheck.NoCatalogue),
        new("duplicate entries of the tool, one with the argument", Sample(entries: Entry("materialized.pick", "")
            + ",\n" + Entry("materialized.pick", Argument)), MaterializedToolCheck.EntryCount),
        new("duplicate entries of the tool, both with the argument", Sample(
            entries: Entry("materialized.pick", Argument) + ",\n" + Entry("materialized.pick", Argument)),
            MaterializedToolCheck.EntryCount),
        new("no entry of the tool", Sample(entries: Entry("other.tool", Argument)), MaterializedToolCheck.EntryCount),
    ];

    static Case[] CatalogueEntry() =>
    [
        new("the argument listed under another tool", Sample(entries: Entry("materialized.pick", "") + ",\n"
            + Entry("other.tool", Argument)), MaterializedToolCheck.ArgumentMissing),
        new("a commented-out argument", Sample(entries: Entry("materialized.pick", "// " + Argument + "\n")),
            MaterializedToolCheck.ArgumentMissing),
        new("the argument inside the text of another argument", Sample(entries: Entry("materialized.pick",
            "new(\"x\", \"string\", false, \"" + Argument.Replace("\"", "\\\"") + "\", false, null)")),
            MaterializedToolCheck.ArgumentMissing),
        new("the argument nested in another argument's initializer", Sample(entries: Entry("materialized.pick",
            "new(\"x\", \"string\", false, null, false, new global::X[] { " + Argument + " })")),
            MaterializedToolCheck.ArgumentMissing),
        new("the argument listed twice", Sample(entries: Entry("materialized.pick", Argument + ", " + Argument)),
            MaterializedToolCheck.ArgumentMissing),
        new("an initializer with the argument that is called on", Sample(entries: EntryWith(
            "new global::Neemle.ApiLite.McpToolArgumentSpec[] { " + Argument + " }.Where(_ => false).ToArray()")),
            MaterializedToolCheck.ArgumentMissing),
        new("an entry of the tool in a comment", Sample(entries: Entry("materialized.pick", ""),
            before: "// " + Entry("materialized.pick", Argument) + "\n"), MaterializedToolCheck.ArgumentMissing),
    ];

    static string Entry(string tool, string arguments) =>
        $"new(\"{tool}\", \"pick one\", new global::Neemle.ApiLite.McpToolArgumentSpec[] {{ {arguments} }}, null)";

    static string EntryWith(string argumentList) => $"new(\"materialized.pick\", \"pick one\", {argumentList}, null)";

    static string Wrapper(string body) =>
        "static async Task<string> MaterializedPickTool(IServiceProvider __sp)\n{\n" + body + "\n}\n";

    static string Helper(string body) => "static void Helper()\n{\n" + body + "\n}\n";

    // The generated text with the parts a case changes: the catalogue entries (or the whole catalogue), the body of the
    // wrapper (or the whole wrapper), another tool's wrapper, text before the catalogue and text after the wrappers.
    static string Sample(string? entries = null, string? catalogue = null, string pick = Statements,
        string other = "", string? wrapper = null, string before = "", string after = "") =>
        "// <auto-generated/>\n" + before
        + (catalogue ?? CatalogueHead
            + (entries ?? Entry("materialized.pick", Argument) + ",\n" + Entry("other.tool", "")) + "\n};\n")
        + (wrapper ?? Wrapper(pick))
        + "static async Task<string> OtherTool(IServiceProvider __sp)\n{\n" + other + "\n}\n" + after;
}
