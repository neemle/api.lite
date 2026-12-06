using System.Text.RegularExpressions;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape of
// materialized.pick. The catalogue entry of that tool lists the argument, and the wrapper of that tool (and no other
// wrapper) reads it and hands it to the shape's two-argument constructor. The text is read through
// GeneratedLayout.Tight (Composer breaks long calls over lines) and a pattern counts only where it starts in code,
// not inside a string or a comment. SelfTest plants each way the check could be satisfied by something else.
internal static class MaterializedToolCheck
{
    private const string Entry = @"new\(""materialized\.pick"",""[^""]*"",new global::Neemle\.ApiLite"
        + @"\.McpToolArgumentSpec\[\]\{[^}]*new\(""added"",""string"",false,null,false,null\)";

    private const string Read = @"var (?<v>__k\d+) = global::Neemle\.ApiLite\.McpArgs\.Str\(__a,""added""\);";

    private const string Wrapper = "Task<string> MaterializedPickTool(";

    internal static List<string> Faults(string generated)
    {
        var faults = new List<string>();
        var tools = GeneratedLayout.Tight(generated);
        if (GeneratedLayout.Find(tools, Entry) is null)
            faults.Add("the catalogue entry of materialized.pick does not list the argument added");
        var wrapper = WrapperOf(tools);
        var read = GeneratedLayout.Find(wrapper, Read);
        var hand = read is null ? null : GeneratedLayout.Find(wrapper, @"\.Pick\(new global::PackConsumer"
            + @"\.Materialized\.MaterializedToolShape\(__b\d+," + read.Groups["v"].Value + @"\)\)");
        if (hand is null)
            faults.Add("the wrapper of materialized.pick does not read the argument added and hand it to the "
                + "shape's two-argument constructor");
        return faults;
    }

    // The text of the wrapper method of materialized.pick: from its declaration to the next wrapper's.
    static string WrapperOf(string tools)
    {
        var start = tools.IndexOf(Wrapper, StringComparison.Ordinal);
        if (start < 0) return "";
        var end = tools.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? tools[start..] : tools[start..end];
    }

    internal static void SelfTest(List<string> failures)
    {
        var bad = new List<string>();
        var good = Sample(Statements, "", Args);
        foreach (var (name, text, accepted) in Cases(good))
            if ((Faults(text).Count == 0) != accepted)
                bad.Add($"MCP_SELF_TEST {name}: " + (accepted ? "refused" : "accepted"));
        failures.AddRange(bad);
        if (bad.Count == 0)
            Console.WriteLine("  materialized tool check self-test: 2 layouts accepted, 5 planted samples refused");
    }

    static (string Name, string Text, bool Accepted)[] Cases(string good) =>
    [
        ("the generated text", good, true),
        ("the same text with every call broken over lines",
            good.Replace(", ", ",\n    ").Replace("(", "(\n    "), true),
        ("the statements in another tool's wrapper", Sample("", Statements, Args), false),
        ("the statements inside a verbatim string", Sample("var s = @\"" + Statements.Replace("\"", "\"\"") + "\";",
            "", Args), false),
        ("the statements inside a comment", Sample("// " + Statements.Replace("\n", "\n// "), "", Args), false),
        ("the argument listed under another tool", good.Replace(Args, "").Replace("OTHER_ARGS", Args), false),
        ("no wrapper of the tool at all", good.Replace(Wrapper, "Task<string> NothingTool("), false),
    ];

    const string Args = "new(\"added\", \"string\", false, null, false, null)";

    const string Statements =
        "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n"
        + "var __o = await c.Pick(new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1));";

    static string Sample(string pick, string other, string args) =>
        "static readonly object[] Entries = [\n"
        + "  new(\"materialized.pick\", \"pick one\", new global::Neemle.ApiLite.McpToolArgumentSpec[] { " + args
        + " }, null),\n"
        + "  new(\"other.tool\", \"x\", new global::Neemle.ApiLite.McpToolArgumentSpec[] { OTHER_ARGS }, null) ];\n"
        + "static async Task<string> MaterializedPickTool(IServiceProvider __sp)\n{\n" + pick + "\n}\n"
        + "static async Task<string> OtherTool(IServiceProvider __sp)\n{\n" + other + "\n}\n";
}
