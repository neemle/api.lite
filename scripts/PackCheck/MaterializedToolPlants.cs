namespace PackCheck;

// The self-test of MaterializedToolCheck (APIL-60): the generated text of the tool, and each way a check that reads
// text could be satisfied by something else. A sample is a text with the catalogue entries, the wrapper body, a helper
// and the text around them made by the case; each refused sample must be refused for the reason it is planted for.
internal static class MaterializedToolPlants
{
    private const string Argument = "new(\"added\", \"string\", false, null, false, null)";

    private const string Statements =
        "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n"
        + "var __o = await c.Pick(new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1));";

    internal static void SelfTest(List<string> failures)
    {
        var bad = new List<string>();
        var cases = Cases();
        foreach (var (name, text, fault) in cases)
        {
            var found = MaterializedToolCheck.Faults(text);
            if (fault is null && found.Count > 0) bad.Add($"MCP_SELF_TEST {name}: refused for '{found[0]}'");
            if (fault is not null && !found.Contains(fault))
                bad.Add($"MCP_SELF_TEST {name}: " + (found.Count == 0 ? "accepted" : $"refused for '{found[0]}'"));
        }

        failures.AddRange(bad);
        if (bad.Count == 0)
        {
            var accepted = cases.Count(c => c.Fault is null);
            Console.WriteLine($"  materialized tool check self-test: {accepted} texts accepted, "
                + $"{cases.Length - accepted} planted samples refused for their own reason");
        }
    }

    static (string Name, string Text, string? Fault)[] Cases() =>
        [.. Accepted(), .. WrapperCases(), .. CatalogueCases()];

    static (string Name, string Text, string? Fault)[] Accepted() =>
    [
        ("the generated text", Sample(), null),
        ("the same text with every call broken over lines",
            Sample().Replace(", ", ",\n    ").Replace("(", "(\n "), null),
        ("braces and quotes in strings inside the wrapper", Sample(pick: "var s = \"}{ \\\" \";\n" + Statements), null),
        ("a comment inside the wrapper", Sample(pick: "// }\n" + Statements + "\n/* { */"), null),
    ];

    static (string Name, string Text, string? Fault)[] WrapperCases() =>
    [
        ("the statements in another tool's wrapper", Sample(pick: "", other: Statements),
            MaterializedToolCheck.WrapperFault),
        ("the statements in a helper after a broken wrapper", Sample(pick: "", after: Helper(Statements)),
            MaterializedToolCheck.WrapperFault),
        ("the statements inside a raw string", Sample(pick: "var s = \"\"\"\n" + Statements + "\n\"\"\";"),
            MaterializedToolCheck.WrapperFault),
        ("the statements inside a comment", Sample(pick: "// " + Statements.Replace("\n", "\n// ")),
            MaterializedToolCheck.WrapperFault),
        ("a wrapper that exists only in a comment",
            Sample(wrapper: "// " + Wrapper(Statements).Replace("\n", "\n// ")), MaterializedToolCheck.NoWrapper),
        ("no wrapper at all", Sample().Replace("MaterializedPickTool", "NothingTool"), MaterializedToolCheck.NoWrapper),
        ("the read local is not the constructor argument",
            Sample(pick: Statements.Replace("__b0, __k1", "__b0, __k9")), MaterializedToolCheck.WrapperFault),
        .. Reassigned("the read local is overwritten before the constructor", "__k1 = null;"),
        .. Reassigned("the read local is appended to before the constructor", "__k1 += \"x\";"),
        .. Reassigned("the read local is filled by ??= before the constructor", "__k1 ??= \"x\";"),
        .. Reassigned("the read local is handed on as an out argument", "Fill(out __k1);"),
        .. Reassigned("the read local is handed on as a ref argument", "Fill(ref __k1);"),
        .. Reassigned("the read local is stepped before the constructor", "__k1++;"),
    ];

    // One sample whose only fault is the statement written between the read and the constructor.
    static (string Name, string Text, string? Fault)[] Reassigned(string name, string statement) =>
        [(name, Sample(pick: Statements.Replace("var __o", statement + "\nvar __o")),
            MaterializedToolCheck.WrapperFault)];

    static (string Name, string Text, string? Fault)[] CatalogueCases() =>
    [
        ("the argument listed under another tool", Sample(entries: Entry("materialized.pick", "") + ",\n"
            + Entry("other.tool", Argument)), MaterializedToolCheck.CatalogueFault),
        ("a commented-out argument", Sample(entries: Entry("materialized.pick", "// " + Argument + "\n")),
            MaterializedToolCheck.CatalogueFault),
        ("the argument inside the text of another argument", Sample(entries: Entry("materialized.pick",
            "new(\"x\", \"string\", false, \"" + Argument.Replace("\"", "\\\"") + "\", false, null)")),
            MaterializedToolCheck.CatalogueFault),
        ("the argument nested in another argument's initializer", Sample(entries: Entry("materialized.pick",
            "new(\"x\", \"string\", false, null, false, new global::X[] { " + Argument + " })")),
            MaterializedToolCheck.CatalogueFault),
        ("an entry of the tool outside the catalogue", Sample(entries: Entry("materialized.pick", ""),
            before: "static readonly object Detached = " + Entry("materialized.pick", Argument) + ";\n"),
            MaterializedToolCheck.CatalogueFault),
        ("an entry of the tool in a comment", Sample(entries: Entry("materialized.pick", ""),
            before: "// " + Entry("materialized.pick", Argument) + "\n"), MaterializedToolCheck.CatalogueFault),
    ];

    static string Entry(string tool, string arguments) =>
        $"new(\"{tool}\", \"pick one\", new global::Neemle.ApiLite.McpToolArgumentSpec[] {{ {arguments} }}, null)";

    static string Wrapper(string body) =>
        "static async Task<string> MaterializedPickTool(IServiceProvider __sp)\n{\n" + body + "\n}\n";

    static string Helper(string body) => "static void Helper()\n{\n" + body + "\n}\n";

    // The generated text with the parts a case changes: the catalogue entries, the body of the wrapper (or the whole
    // wrapper), another tool's wrapper, text before the catalogue and text after the wrappers.
    static string Sample(string? entries = null, string pick = Statements, string other = "", string? wrapper = null,
        string before = "", string after = "") =>
        "// <auto-generated/>\n" + before
        + "static readonly object[] Entries = new global::Neemle.ApiLite.McpToolSpec[]\n{\n"
        + (entries ?? Entry("materialized.pick", Argument) + ",\n" + Entry("other.tool", "")) + "\n};\n"
        + (wrapper ?? Wrapper(pick))
        + "static async Task<string> OtherTool(IServiceProvider __sp)\n{\n" + other + "\n}\n" + after;
}
