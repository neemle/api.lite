using F = PackCheck.MaterializedToolCheck;

namespace PackCheck;

// The self-test of MaterializedToolCheck (APIL-60): the text the generators write for the tool of the materialized peer
// consumer (the real text, as the consumer build prints it, laid out by Composer), and each kind of mutation of it. An
// accepted sample has no fault; a planted one has exactly one, the one it is planted for, and for a template mismatch
// the first differing token is named, so a sample that is refused for a second reason, or for another one, or at
// another token, is a defect of the check. Every planted sample is really broken: it holds the defect its name says
// and nothing else is wrong with it.
internal static class MaterializedToolPlants
{
    private const string ReadName =
        "var __k0 = global::Neemle.ApiLite.McpArgs.Str(__a, \"name\");\nif (__k0 is not { } __b0)\n{\n"
        + "    return global::Neemle.ApiLite.McpWire.ToolError(__id, \"Nothing to pick\");\n}\n";

    private const string ReadAdded = "var __k1 = global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");\n";

    private const string AdmitTenancy =
        "if (await AdmitTenancy(\n    __sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree,"
        + " null, null, null, null) is { } __admission0)\n{\n    return __admission0;\n}\n";

    private const string Refusal = "global::Neemle.ApiLite.AdmissionRefusal.McpAnswer(__http, __id)";

    // The admission stage block of APIL-27, as the generator writes it for a tool that asks no tenant or scope.
    private const string Stage =
        "var __stage = global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions\n"
        + "    .GetService<global::Neemle.ApiLite.IAdmissionStage>(__sp);\nif (__stage is not null)\n{\n"
        + "    var __http = global::Neemle.ApiLite.AdmissionRefusal.ContextOf(__sp);\n"
        + "    if (!await __stage.AdmitAsync(__http))\n    {\n"
        + "        return " + Refusal + ";\n    }\n}\n";

    private const string Admit = AdmitTenancy + Stage;

    private const string Call =
        "new global::PackConsumer.Materialized.MaterializedTools().Pick(\n"
        + "    new global::PackConsumer.Materialized.MaterializedToolShape(__b0, __k1))";

    private const string Results =
        "if (__outcome.Error is { } __e)\n{\n    return __e.Kind is "
        + "global::Neemle.ApiLite.OutcomeErrorKind.NotFound or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden ? "
        + "global::Neemle.ApiLite.McpWire.ToolError(\n        __id,\n        \"Nothing to pick\") : "
        + "global::Neemle.ApiLite.McpWire.ToolError(\n        __id,\n        __e.Message,\n"
        + "        global::Neemle.ApiLite.McpWire.BuildToolErrorEnvelope(__e.Kind, __e.Message));\n}\n"
        + "if (__outcome.Value is not { } __v)\n{\n"
        + "    return global::Neemle.ApiLite.McpWire.ToolError(__id, \"Nothing to pick\");\n}\n"
        + "return global::Neemle.ApiLite.McpWire.ToolText(\n"
        + "    __id, global::PackConsumer.Materialized.DoneView.Render(__v));\n";

    private const string Open =
        "private async global::System.Threading.Tasks.Task<string> MaterializedPickTool(\n"
        + "    global::System.IServiceProvider __sp,\n    global::Neemle.ApiLite.McpCaller __pat,\n    string __id,\n"
        + "    global::System.Guid __uid,\n    global::System.Text.Json.JsonElement __a)\n{\n";

    private const string AddedSpec = "new(\"added\", \"string\", false, null, false, null)";

    private const string NameSpec = "new(\"name\", \"string\", true, null, false, null)";

    private const string ArrayHead = "new global::Neemle.ApiLite.McpToolArgumentSpec[]";

    private const string CatalogueHead =
        "private static global::System.Collections.Generic.IReadOnlyList<global::Neemle.ApiLite.McpToolSpec> "
        + "GeneratedCatalogue() => new global::Neemle.ApiLite.McpToolSpec[]\n{\n";

    private const string Dispatch =
        "private static global::System.Collections.Generic.IReadOnlyDictionary<string, string>\n"
        + "    GeneratedOutputSchemas() => new global::System.Collections.Generic.Dictionary<string, string>(\n"
        + "    global::System.StringComparer.Ordinal)"
        + " { };\n\nprivate global::System.Threading.Tasks.Task<string>? GeneratedTool(\n    string __name,\n"
        + "    global::System.IServiceProvider __sp,\n    global::Neemle.ApiLite.McpCaller __pat,\n    string __id,\n"
        + "    global::System.Guid __uid,\n    global::System.Text.Json.JsonElement __a) => __name switch\n{\n";

    private const string Arm = "    \"materialized.pick\" => MaterializedPickTool(__sp, __pat, __id, __uid, __a),\n";

    private const string DispatchEnd = "    _ => null\n};\n";

    private static readonly string Pick = "var __outcome = await " + Call + ";\n";

    private static readonly string OtherEntry = Entry("other.tool", "x", AddedSpec);

    private static readonly string PickEntry = Entry("materialized.pick", "pick one", NameSpec + ",\n" + AddedSpec);

    private sealed record Case(string Name, string Text, string? Fault, string Detail = "");

    // The parts of a sample a case changes: the wrapper (its whole text), the catalogue entries (or the whole
    // catalogue), the header of the type, text after the members inside the type and text after the type.
    private sealed record Parts
    {
        internal string[]? Statements { get; init; }

        internal string? Wrapper { get; init; }

        internal string? Entries { get; init; }

        internal string? Catalogue { get; init; }

        internal string? Arms { get; init; }

        internal string? Switch { get; init; }

        internal string After { get; init; } = "";

        internal string Outside { get; init; } = "";

        internal string Type { get; init; } = "public partial class MaterializedMcp";
    }

    internal static void SelfTest(List<string> failures)
    {
        var bad = new List<string>();
        var cases = Cases();
        foreach (var (name, text, fault, detail) in cases)
        {
            var found = F.Faults(text);
            var right = fault is null
                ? found.Count == 0
                : found.Count == 1 && found[0].StartsWith(fault, StringComparison.Ordinal)
                    && found[0].Contains(detail, StringComparison.Ordinal);
            if (!right)
                bad.Add($"MCP_SELF_TEST {name}: expected [{fault} {detail}], found [{string.Join(" | ", found)}]");
            if (F.Independent(text) is { Count: > 1 } alone)
                bad.Add($"MCP_SELF_TEST {name}: more than one independent check refuses it: "
                    + string.Join(" | ", alone));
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
        .. Accepted(), .. Unreadable(), .. Statements(), .. StageBlock(), .. StageText(), .. WrittenWords(),
        .. PickCall(), .. Reads(), .. WrapperHome(), .. Catalogue(), .. CatalogueHome(), .. Entries(), .. Locals(),
        .. Dispatching(), .. OneType(), .. Spelling(),
    ];

    static Case[] Accepted() =>
    [
        new("the real generated text", Sample(), null),
        new("the same text with every call broken over lines", Sample().Replace(", ", ",\n    "), null),
        new("comments in the wrapper", W(ReadName, "// }\n", ReadAdded, "/* { */\n", Admit, Pick, Results), null),
        new("#nullable and #pragma directives in the wrapper",
            W(ReadName, ReadAdded, "#pragma warning disable X\n", Admit, Pick, Results), null),
        new("the type nested in a block namespace",
            Sample().Replace("namespace PackConsumer.Materialized;", "namespace PackConsumer.Materialized\n{") + "}\n",
            null),
        new("another numbering of the locals and another type name",
            Sample().Replace("__k1", "__k8").Replace("__b0", "__b9").Replace("__k0", "__k7")
                .Replace("__admission0", "__admission3").Replace("MaterializedMcp", "Other"), null),
        new("#nullable disable and #pragma warning restore",
            "#nullable disable\n#pragma warning restore X, Y\n" + Sample(), null),
        new("the name of the catalogue method read by nameof",
            Sample(new() { After = "private const string N = nameof(GeneratedCatalogue);\n" }), null),
        new("the catalogue method called", Sample(new() { After = "private int N() => GeneratedCatalogue().Count;\n" }),
            null),
        new("a comment between the tenancy admission and the stage block",
            W(ReadName, ReadAdded, AdmitTenancy, "// the stage\n", Stage, Pick, Results), null),
    ];

    // Text the check does not read: it refuses it whole.
    static Case[] Unreadable() =>
    [
        new("an #if in the wrapper", W(ReadName, "#if NEVER\n", ReadAdded, "#endif\n", Admit, Pick, Results),
            F.DirectiveFault),
        new("an #if after a form feed", W(ReadName, "\f#if NEVER\n", ReadAdded, "#endif\n", Admit, Pick, Results),
            F.DirectiveFault),
        new("a #line directive", W(ReadName, "#line 7\n", ReadAdded, Admit, Pick, Results), F.DirectiveFault),
        new("a #define directive", "#define NEVER\n" + Sample(), F.DirectiveFault),
        new("a #region directive", W(ReadName, "#region r\n", ReadAdded, "#endregion\n", Admit, Pick, Results),
            F.DirectiveFault),
        new("a string that never ends", W(ReadName, ReadAdded, Admit, Pick, Results, "var s = \"never ends;"),
            F.MalformedFault),
        new("a block comment that never ends", Sample() + "/* never ends", F.MalformedFault),
        new("a char literal that never ends", Sample() + "var c = 'x;", F.MalformedFault),
        new("a verbatim identifier in the catalogue", Sample(new() { Entries = PickEntry + ",\n@other" }),
            F.UnmodelledFault),
        new("an interpolated string in the catalogue", Sample(new() { Entries = PickEntry + ",\n$\"{x}\"" }),
            F.UnmodelledFault),
        new("the read local overwritten by a verbatim identifier",
            W(ReadName, ReadAdded, "@__k1 = null;\n", Admit, Pick, Results), F.UnmodelledFault),
        new("the read local overwritten inside an interpolated string",
            W(ReadName, ReadAdded, "var s = $\"{__k1 = null}\";\n", Admit, Pick, Results), F.UnmodelledFault),
    ];

    // The statements of the wrapper: one more, one fewer, in another order, and the read local written to.
    static Case[] Statements() =>
    [
        new("a statement added after the read", W(ReadName, ReadAdded, "Log(__k1);\n", Admit, Pick, Results),
            F.WrapperMismatch, "found `Log`"),
        new("a statement removed (the tenancy admission)", W(ReadName, ReadAdded, Pick, Results), F.WrapperMismatch,
            "expected `if`, found `var`"),
        new("the statements reordered", W(ReadAdded, ReadName, Admit, Pick, Results), F.WrapperMismatch,
            "expected `\"name\"`, found `\"added\"`"),
        new("the results block missing", W(ReadName, ReadAdded, Admit, Pick), F.WrapperMismatch,
            "expected `if`, found `}`"),
        Written("the read local overwritten", "__k1 = null;"),
        Written("the read local appended to", "__k1 += \"x\";"),
        Written("the read local filled by ??=", "__k1 ??= \"x\";"),
        Written("the read local handed on as out", "Fill(out __k1);"),
        Written("the read local handed on as ref", "Fill(ref __k1);"),
        Written("the read local stepped", "__k1++;"),
        Written("the read local a target of a deconstruction", "(__x, __k1) = (1, 2);"),
        Written("a second local of the same name in a block", "{ var __k1 = \"x\"; }"),
    ];

    // The admission stage block (APIL-27) is fixed text: it stands after the tenancy admission and before the call.
    static Case[] StageBlock() =>
    [
        new("the stage block dropped", W(ReadName, ReadAdded, AdmitTenancy, Pick, Results), F.WrapperMismatch,
            "expected `__stage`, found `__outcome`"),
        new("the stage block moved after the call", W(ReadName, ReadAdded, AdmitTenancy, Pick, Stage, Results),
            F.WrapperMismatch, "expected `__stage`, found `__outcome`"),
        new("the stage block before the tenancy admission", W(ReadName, ReadAdded, Stage, AdmitTenancy, Pick, Results),
            F.WrapperMismatch, "expected `if`, found `var`"),
        new("a second use of the stage before it is resolved",
            W(ReadName, ReadAdded, AdmitTenancy, "Log(__stage);\n", Stage, Pick, Results), F.WrapperMismatch,
            "expected `var`, found `Log`"),
        new("the first read local named like the stage",
            W(ReadName.Replace("__k0", "__stage"), ReadAdded, Admit, Pick, Results), F.WrapperMismatch,
            "expected a placeholder `l_k0`, found `__stage`"),
    ];

    // What the stage block says: resolved, guarded, awaited, negated, and refused with McpAnswer(__http, __id).
    static Case[] StageText() =>
    [
        Staged("AdmitAsync not awaited", Stage.Replace("!await __stage", "!__stage"),
            "expected `await`, found `__stage`"),
        Staged("the answer of AdmitAsync not negated", Stage.Replace("(!await", "(await"),
            "expected `!`, found `await`"),
        Staged("the refusal returns null", Stage.Replace(Refusal, "null"), "expected `global`, found `null`"),
        Staged("the refusal returns another call", Stage.Replace(".McpAnswer(", ".Other("),
            "expected `McpAnswer`, found `Other`"),
        Staged("the refusal returns with the arguments swapped", Stage.Replace("(__http, __id)", "(__id, __http)"),
            "expected `__http`, found `__id`"),
        Staged("the refusal built and not returned", Stage.Replace("return " + Refusal, Refusal),
            "expected `return`, found `global`"),
        Staged("the stage resolved as another type", Stage.Replace("IAdmissionStage", "IOther"),
            "expected `IAdmissionStage`, found `IOther`"),
        Staged("the guard that runs for a missing stage", Stage.Replace("is not null", "is null"),
            "expected `not`, found `null`"),
        Staged("the stage asked without its guard", Stage.Replace("if (__stage is not null)\n{", "{"),
            "expected `if`, found `{`"),
    ];

    // A free local is never a word the template writes: one plant per word, each word typed out here. The list is not
    // read from the check, so a rule narrowed to fewer words leaves plants that refuse nothing (and the self-test red).
    static Case[] WrittenWords() =>
    [
        Word("__http"), Word("__outcome"), Word("__e"), Word("__v"), Word("__sp"), Word("__pat"), Word("__id"),
        Word("__uid"), Word("__a"),
    ];

    static Case Word(string word) =>
        new($"the first read local named {word}", W(ReadName.Replace("__k0", word), ReadAdded, Admit, Pick, Results),
            F.WrapperMismatch, $"expected a placeholder `l_k0`, found `{word}`");

    static Case Staged(string name, string stage, string detail) =>
        new(name, W(ReadName, ReadAdded, AdmitTenancy, stage, Pick, Results), F.WrapperMismatch, detail);

    static Case Written(string name, string line) =>
        new(name, W(ReadName, ReadAdded, line + "\n", Admit, Pick, Results), F.WrapperMismatch, "expected `if`");

    // The one call of Pick: wrapped in an if, in a lambda, in a local function, called twice, by conditional access, on
    // another receiver, with the arguments in another order.
    static Case[] PickCall() =>
    [
        new("Pick wrapped in an if",
            PickAs("var __outcome = default(object);\nif (false) __outcome = await " + Call + ";\n"),
            F.WrapperMismatch, "expected `await`, found `default`"),
        new("Pick in a lambda", PickAs("var __f = async () => await " + Call + ";\nvar __outcome = await __f();\n"),
            F.WrapperMismatch, "expected `__outcome`, found `__f`"),
        new("Pick in a local function",
            PickAs("async global::System.Threading.Tasks.Task<object> F() { return await " + Call
                + "; }\nvar __outcome = await F();\n"), F.WrapperMismatch, "expected `var`, found `async`"),
        new("Pick in a lambda assigned from an initializer",
            PickAs("var __f = new[] { 1 }.Select(_ => " + Call + ");\nvar __outcome = await __f.First();\n"),
            F.WrapperMismatch, "expected `__outcome`, found `__f`"),
        new("Pick called twice", PickAs(Pick + "var __p = await " + Call + ";\n"), F.WrapperMismatch, "expected `if`"),
        new("Pick by conditional access", PickAs(Pick.Replace("MaterializedTools().Pick", "MaterializedTools()?.Pick")),
            F.WrapperMismatch, "expected `.`, found `?.`"),
        new("Pick by chained conditional access",
            PickAs(Pick.Replace("MaterializedTools().Pick", "MaterializedTools()?.Self()?.Pick")), F.WrapperMismatch,
            "expected `.`, found `?.`"),
        new("Pick on another receiver", PickAs(Pick.Replace("MaterializedTools()", "Other()")), F.WrapperMismatch,
            "expected `MaterializedTools`, found `Other`"),
        new("the shape's arguments in another order", PickAs(Pick.Replace("(__b0, __k1)", "(__k1, __b0)")),
            F.WrapperMismatch, "expected a placeholder `l_b0`, found `__k1`"),
        new("the shape takes another local", PickAs(Pick.Replace("(__b0, __k1)", "(__b0, __k9)")), F.WrapperMismatch,
            "expected a placeholder `l_k1`, found `__k9`"),
    ];

    static string PickAs(string pick) => W(ReadName, ReadAdded, Admit, pick, Results);

    // What is read, and under which key.
    static Case[] Reads() =>
    [
        new("the argument read under another key", W(ReadName, ReadAdded.Replace("\"added\"", "\"other\""), Admit,
            Pick, Results), F.WrapperMismatch, "expected `\"added\"`, found `\"other\"`"),
        new("the first read reads the key added (name never read)",
            W(ReadName.Replace("\"name\"", "\"added\""), ReadAdded, Admit, Pick, Results), F.WrapperMismatch,
            "expected `\"name\"`, found `\"added\"`"),
        new("the key of the first read spelled with an escape",
            W(ReadName.Replace("\"name\"", "\"\\u006eame\""), ReadAdded, Admit, Pick, Results), F.WrapperMismatch,
            "expected `\"name\"`"),
        new("a refusal message changed",
            W(ReadName.Replace("Nothing to pick", "other"), ReadAdded, Admit, Pick, Results), F.WrapperMismatch,
            "expected `\"Nothing to pick\"`, found `\"other\"`"),
        new("the first read local a verbatim spelling",
            W(ReadName.Replace("__k0", "@__k0"), ReadAdded, Admit, Pick, Results), F.UnmodelledFault),
    ];

    // Where the wrapper is declared, how often and whether it is a member of the type.
    static Case[] WrapperHome() =>
    [
        new("no wrapper at all",
            Sample().Replace("Task<string> MaterializedPickTool(", "Task<string> NothingTool("), F.NoWrapper),
        new("a wrapper that returns another type",
            Sample(new() { Wrapper = Wrapper().Replace("Task<string>", "Task<int>") }), F.WrapperMismatch,
            "expected `string`, found `int`"),
        new("the wrapper declared twice", Sample(new() { After = Wrapper() }), F.TwoWrappers),
        new("the wrapper declared again with another return type",
            Sample(new() { After = "private async Task<int> MaterializedPickTool() { return 0; }\n" }), F.TwoWrappers),
        new("the wrapper declared again with a verbatim name",
            Sample(new() { After = "private Task<int> @MaterializedPickTool() => null;\n" }), F.UnmodelledFault),
        new("the wrapper called by name elsewhere",
            Sample(new() { After = "private void Use() { MaterializedPickTool(null, null, null, default, null); }\n" }),
            F.TwoWrappers),
        new("the wrapper a local function of a method",
            Sample(new() { Wrapper = "", After = "private void M()\n{\n" + Wrapper() + "}\n" }), F.NotAMember),
        new("the wrapper a local function of a generic method with a constraint",
            Sample(new() { Wrapper = "", After = "private void M<T>() where T : class\n{\n" + Wrapper() + "}\n" }),
            F.NotAMember),
        new("the wrapper outside every type", Sample(new() { Wrapper = "", Outside = Wrapper() }), F.NotAMember),
        new("an expression-bodied wrapper", Sample(new()
            {
                Wrapper = "private async global::System.Threading.Tasks.Task<string> MaterializedPickTool(\n"
                    + "    global::System.IServiceProvider __sp) => Run();\n",
            }), F.WrapperMismatch, "expected `,`, found `)`"),
    ];

    // Where the catalogue is declared and how many entries of the tool it holds.
    static Case[] Catalogue() =>
    [
        new("a catalogue array that is not the catalogue method", Sample(new()
            {
                Catalogue = "static readonly object E = new global::Neemle.ApiLite.McpToolSpec[]\n{\n" + PickEntry
                    + "\n};\n",
            }),
            F.NoCatalogue),
        new("a catalogue member with the argument beside one without it", Sample(new()
            {
                Entries = Entry("materialized.pick", "pick one", NameSpec),
                After = "static readonly object D = new global::Neemle.ApiLite.McpToolSpec[] { " + PickEntry + " };\n",
            }), F.EntryMismatch, "expected `,`, found `}`"),
        new("two catalogue methods", Sample(new() { After = CatalogueText(PickEntry) }), F.NoCatalogue),
        new("a call on the catalogue array", Sample(new()
            { Catalogue = CatalogueHead + PickEntry + "\n}.Take(0).ToArray();\n" }), F.NoCatalogue),
        new("the catalogue in the body of a method", Sample(new()
            { Catalogue = "private void Local()\n{\n" + CatalogueText(PickEntry) + "}\n" }), F.NotAMember),
        new("the catalogue outside every type", Sample(new() { Catalogue = "", Outside = CatalogueText(PickEntry) }),
            F.NotAMember),
        new("the catalogue member after another token",
            Sample(new() { Catalogue = "unsafe " + CatalogueText(PickEntry) }), F.NoCatalogue),
    ];

    static Case[] CatalogueHome() =>
    [
        new("duplicate entries of the tool, one with the argument", Sample(new()
            { Entries = Entry("materialized.pick", "pick one", NameSpec) + ",\n" + PickEntry }), F.EntryCount),
        new("duplicate entries of the tool, both with the argument",
            Sample(new() { Entries = PickEntry + ",\n" + PickEntry }), F.EntryCount),
        new("no entry of the tool", Sample(new() { Entries = Entry("other.tool", "x", AddedSpec) }), F.EntryCount),
        new("a duplicate entry spelled with an explicit constructor", Sample(new()
            {
                Entries = PickEntry + ",\nnew global::Neemle.ApiLite.McpToolSpec(\"materialized.pick\", \"x\", null)",
            }), F.EntryForm),
        new("a duplicate entry whose name is spelled with an escape", Sample(new()
            { Entries = PickEntry + ",\n" + Entry("materialized\\u002epick", "pick one", AddedSpec) }), F.EntryForm),
    ];

    // The argument named added, once, in the form the generators write, and a description that is a plain string.
    static Case[] Entries() =>
    [
        new("the argument listed under another tool", Sample(new()
            { Entries = Entry("materialized.pick", "pick one", NameSpec) + ",\n" + OtherEntry }),
            F.EntryMismatch, "expected `,`, found `}`"),
        new("a commented-out argument", EntryWith(NameSpec + ",\n// " + AddedSpec + "\n"), F.EntryMismatch,
            "expected `new`, found `}`"),
        new("the argument listed twice", EntryWith(NameSpec + ",\n" + AddedSpec + ",\n" + AddedSpec), F.EntryMismatch,
            "expected `}`, found `,`"),
        new("the argument with another specification", EntryWith(NameSpec + ",\n"
            + AddedSpec.Replace("false", "true")), F.EntryMismatch, "expected `false`, found `true`"),
        new("the argument name spelled with an escape", EntryWith(NameSpec + ",\n"
            + AddedSpec.Replace("\"added\"", "\"\\u0061dded\"")), F.EntryMismatch,
            "expected `\"added\"`, found `\"\\u0061dded\"`"),
        new("the argument spelled with an explicit constructor", EntryWith(NameSpec + ",\n"
            + "new global::Neemle.ApiLite.McpToolArgumentSpec(\"added\", \"string\", false, null, false, null)"),
            F.EntryMismatch, "expected `(`, found `global`"),
        new("the argument nested in another argument's initializer", EntryWith(NameSpec + ",\n"
            + "new(\"x\", \"string\", false, null, false, new global::X[] { " + AddedSpec + " })"), F.EntryMismatch,
            "expected `\"added\"`, found `\"x\"`"),
        new("an initializer that is called on", Sample(new()
            {
                Entries = "new(\"materialized.pick\", \"pick one\", " + ArrayHead + " { " + NameSpec + ", " + AddedSpec
                    + " }.Where(_ => false).ToArray())",
            }), F.EntryMismatch, "expected `)`, found `.`"),
        new("a description that is a verbatim string",
            Sample(new() { Entries = PickEntry.Replace("\"pick one\"", "@\"pick one\"") }), F.EntryMismatch,
            "expected a placeholder `s_description`, found `@\"pick one\"`"),
        new("a description spelled with an escape", Sample(new()
            { Entries = PickEntry.Replace("\"pick one\"", "\"pick\\u0020one\"") }), F.EntryMismatch,
            "expected a placeholder `s_description`, found `\"pick\\u0020one\"`"),
    ];

    // The locals: of the generated shape, all different.
    static Case[] Locals() =>
    [
        new("both reads named alike", W(ReadName.Replace("__k0", "__k1"), ReadAdded, Admit, Pick, Results),
            F.WrapperMismatch, "expected a placeholder `l_k1`, found `__k1`"),
        new("a discard as the second local",
            W(ReadName, ReadAdded.Replace("__k1", "_"), Admit, Pick.Replace("__k1", "_"), Results), F.WrapperMismatch,
            "expected a placeholder `l_k1`, found `_`"),
        new("a keyword as the first local", W(ReadName.Replace("__k0", "await"), ReadAdded, Admit, Pick, Results),
            F.WrapperMismatch, "expected a placeholder `l_k0`, found `await`"),
        new("a number as the first local", W(ReadName.Replace("__k0", "5"), ReadAdded, Admit, Pick, Results),
            F.WrapperMismatch, "expected a placeholder `l_k0`, found `5`"),
        new("a local that is not of the generated shape",
            W(ReadName.Replace("__k0", "__K0"), ReadAdded, Admit, Pick, Results), F.WrapperMismatch,
            "expected a placeholder `l_k0`, found `__K0`"),
        new("the admission local named like the first guard's local",
            W(ReadName, ReadAdded, Admit.Replace("__admission0", "__b0"), Pick, Results), F.WrapperMismatch,
            "expected a placeholder `l_admission`, found `__b0`"),
        new("a keyword as the name of the type", Sample(new() { Type = "public partial class this" }), F.NotAMember),
    ];

    // The dispatch: exactly one arm, token for token, in the same switch of the same type.
    static Case[] Dispatching() =>
    [
        new("no dispatch arm", Sample(new() { Arms = "" }), F.NoDispatch),
        new("the arm calls another method",
            Sample(new() { Arms = Arm.Replace("MaterializedPickTool", "Other") }), F.NoDispatch),
        new("two arms call the wrapper",
            Sample(new() { Arms = Arm + Arm.Replace("materialized.pick", "again") }), F.NoDispatch),
        new("the arm names another tool", Sample(new() { Arms = Arm.Replace("materialized.pick", "other.tool") }),
            F.DispatchMismatch, "expected `\"materialized.pick\"`, found `\"other.tool\"`"),
        new("the arm passes other arguments", Sample(new() { Arms = Arm.Replace("__uid, __a", "__uid, null") }),
            F.DispatchMismatch, "expected `__a`, found `null`"),
        new("a switch on another parameter than the tool's name",
            Sample(new() { Switch = Dispatch.Replace("=> __name switch", "=> __id switch") }), F.DispatchMismatch,
            "the switch: at token"),
        new("the switch in a method of another name",
            Sample(new() { Switch = Dispatch.Replace("GeneratedTool(", "UnusedTool(") }), F.DispatchMismatch,
            "expected `GeneratedTool`, found `UnusedTool`"),
        new("the switch in a member after a token that is no boundary",
            Sample(new() { Switch = Dispatch.Replace("{ };\n\nprivate", "{ } int x private") }), F.DispatchMismatch,
            "does not stand after"),
        new("a guarded arm before the arm",
            Sample(new() { Arms = "    var _ when __name == \"materialized.pick\" => null,\n" + Arm }),
            F.DispatchMismatch, "an arm before it starts `var`"),
        new("an arm of the same tool before the arm",
            Sample(new() { Arms = Arm.Replace("MaterializedPickTool", "Other") + Arm }), F.DispatchMismatch,
            "an arm before it starts `\"materialized.pick\"`"),
        new("a call chained on the arm",
            Sample(new() { Arms = Arm.Replace("__a),", "__a).ContinueWith(_ => \"x\"),") }), F.DispatchMismatch,
            "the arm is followed by `.`, not by `,` or `}`"),
        new("an arm that does not follow a comma",
            Sample(new() { Arms = "    \"z\" => 1\n" + Arm }), F.DispatchMismatch, "the arm stands after `1`"),
    ];

    // The catalogue, the wrapper and the dispatch are direct members of ONE type with the expected header.
    static Case[] OneType() =>
    [
        new("the arm in another type", Sample(new() { Arms = "", Outside = OtherType(Dispatch + Arm + DispatchEnd) }),
            F.DifferentTypes),
        new("the catalogue in another type",
            Sample(new() { Catalogue = "", Outside = OtherType(CatalogueText(PickEntry)) }), F.DifferentTypes),
        new("the wrapper in another type", Sample(new() { Wrapper = "", Outside = OtherType(Wrapper()) }),
            F.DifferentTypes),
        new("a modifier in front of the header of the type",
            Sample(new() { Type = "abstract public partial class MaterializedMcp" }), F.NotAMember),
        new("the wrapper after another token", Sample(new() { Wrapper = "unsafe " + Wrapper() }), F.WrapperMismatch,
            "stands after `unsafe`"),
    ];

    // How the text is spelled: directives, identifiers.
    static Case[] Spelling() =>
    [
        new("#nullable restore", "#nullable restore\n" + Sample(), F.DirectiveFault),
        new("#nullable with another argument", "#nullable enable annotations\n" + Sample(), F.DirectiveFault),
        new("a #pragma checksum", "#pragma checksum \"f.cs\" \"{0000}\" \"00\"\n" + Sample(), F.DirectiveFault),
        new("an identifier spelled with a unicode escape",
            Sample(new() { After = "private Task<int> Materialized\\u0050ickTool() => null;\n" }), F.UnmodelledFault),
    ];

    static string OtherType(string members) => "public partial class Other\n{\n" + members + "}\n";

    static string EntryWith(string arguments) =>
        Sample(new() { Entries = Entry("materialized.pick", "pick one", arguments) });

    static string Entry(string tool, string description, string arguments) =>
        $"new(\n    \"{tool}\",\n    \"{description}\",\n    {ArrayHead}\n    {{\n        {arguments}\n    }})";

    static string CatalogueText(string entries) => CatalogueHead + entries + "\n};\n";

    static string Wrapper() => Wrapped(ReadName, ReadAdded, Admit, Pick, Results);

    static string Wrapped(params string[] statements) => Open + string.Concat(statements) + "}\n";

    // A sample whose wrapper has these statements.
    static string W(params string[] statements) => Sample(new() { Wrapper = Wrapped(statements) });

    // The generated text: the type with the wrapper, the catalogue and the dispatch, as the parts of the case say.
    static string Sample(Parts? parts = null)
    {
        var p = parts ?? new Parts();
        return "// <auto-generated/>\n\n#nullable enable\n\nnamespace PackConsumer.Materialized;\n\n" + p.Type + "\n{\n"
            + (p.Wrapper ?? Wrapper()) + "\n" + (p.Catalogue ?? CatalogueText(p.Entries ?? PickEntry)) + "\n"
            + (p.Switch ?? Dispatch) + (p.Arms ?? Arm) + DispatchEnd + p.After + "}\n" + p.Outside;
    }
}
