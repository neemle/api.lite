# THROWAWAY (APIL-219 QA): one probe of the generator. Each file is written from the pristine tree, then changed.
# mutate.py PRISTINE TREE NAME   apply NAME ("control" applies nothing)
# mutate.py PRISTINE --anchors   count every anchor, write nothing
import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"
FIRST = ("input.Declared.Uses.First(u => u.Model.Token == {use}.Model.Token && u.Resolved == {use}.Resolved\n"
         "            && (u.Index == {use}.Index || !u.Optional && !{use}.Optional))")

MUTANTS = {
    # AC5, type safe: the access question and the parent walk ask with another argument's id.
    "q1-access-id-of-another-argument": ("McpToolGenerator.Access.cs",
        "        var steps = GateQuestions.Gate(hook, Source(chain, use), Forbidding()).ToArray();",
        "        var first = " + FIRST.format(use="use") + ";\n"
        "        var source = Source(chain, use);\n"
        "        source = source with { Ids = source.Ids with\n"
        "            { Asked = model => Plain(ModelHooks.Kind(model.IdType), Present(first)) } };\n"
        "        var steps = GateQuestions.Gate(hook, source, Forbidding()).ToArray();"),
    # AC5, type safe: the permission and the denial row take another argument's id.
    "q2-permission-id-of-another-argument": ("McpToolGenerator.Permission.cs",
        "        var source = Source(ask.Chain, ask.Use);",
        "        var source = Source(ask.Chain, " + FIRST.format(use="ask.Use") + ");"),
    # AC5: the permission question is dropped for the Bound class (DEV ran Resolved and Unscoped).
    "q3-no-permission-bound": ("McpToolGenerator.Permission.cs",
        "            yield return RootCheck(permission, row, input, asks, n);",
        "            if (asks[n].Use.Resolved) yield return RootCheck(permission, row, input, asks, n);"),
    # DEV's M3a again, over every MCP test: does a behaviour test see it, or the golden alone.
    "q4-no-permission-resolved": ("McpToolGenerator.Permission.cs",
        "            yield return RootCheck(permission, row, input, asks, n);",
        "            if (!asks[n].Use.Resolved) yield return RootCheck(permission, row, input, asks, n);"),
    # AC4 probe: an emitter outside Mcp*.cs takes a host method name by position and writes it into a call.
    "p1-name-by-position-outside-mcp": ("RegistrationGenerator.cs",
        "    private static bool DeclaresRefusals(INamedTypeSymbol host)",
        "    internal static void Unlisted(ModelDeclaration model)\n"
        "    {\n"
        "        var (_, _, _, _, methods) = model;\n"
        "        var (_, parentOf, _, _) = methods;\n"
        "        _ = Cs.Id(\"x\").Member(parentOf ?? \"\");\n"
        "    }\n\n"
        "    private static bool DeclaresRefusals(INamedTypeSymbol host)"),
    # AC4 probe: an MCP emitter puts a handed-on name into code by another factory than Member.
    "p2-name-by-another-factory": ("McpToolGenerator.Access.cs",
        "        var (method, argument) = Question(input.Security, input.Declarations, use.Model);",
        "        var (method, argument) = Question(input.Security, input.Declarations, use.Model);\n"
        "        _ = method is null ? null : Cs.Id($\"x.{method}\");"),
}

pristine = pathlib.Path(sys.argv[1]) / GENERATOR
if sys.argv[2] == "--anchors":
    for name, (file, old, _) in MUTANTS.items():
        print(f"{name}: {(pristine / file).read_text().count(old)}")
    sys.exit(0)

target = pathlib.Path(sys.argv[2]) / GENERATOR
name = sys.argv[3]
for file in sorted({file for file, _, _ in MUTANTS.values()}):
    (target / file).write_text((pristine / file).read_text())
if name != "control":
    file, old, new = MUTANTS[name]
    text = (pristine / file).read_text()
    assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
    (target / file).write_text(text.replace(old, new))
    print(f"applied {name} to {file}")
