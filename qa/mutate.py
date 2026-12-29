import pathlib
import sys

path = pathlib.Path(sys.argv[1]) / "src/Neemle.ApiLite.Generator/GateQuestions.cs"
text = path.read_text()


def sub(old, new):
    global text
    assert text.count(old) == 1, (old, text.count(old))
    text = text.replace(old, new)


mutant = sys.argv[2]
if mutant == "q1":
    # every facts stamp of the gate is written after the permission question and its refused block
    sub("        gates.Concat(stage).Concat(permission);\n",
        "        Qa(gates.ToArray(), stage, permission);\n\n"
        "    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CsStatement, string> Held = new();\n\n"
        "    private static IEnumerable<CsStatement> Qa(\n"
        "        CsStatement[] gates, IEnumerable<CsStatement> stage, IEnumerable<CsStatement> permission) =>\n"
        "        gates.Where(s => !Held.TryGetValue(s, out _)).Concat(stage).Concat(permission)\n"
        "            .Concat(gates.Where(s => Held.TryGetValue(s, out _)));\n")
    sub("    internal static CsStatement Stamp(CsExpression facts, ModelDeclaration model, CsExpression id) =>\n"
        "        Cs.Statement(Cs.Assign(Stamped(facts, model), id));\n",
        "    internal static CsStatement Stamp(CsExpression facts, ModelDeclaration model, CsExpression id)\n"
        "    {\n"
        "        var stamp = Cs.Statement(Cs.Assign(Stamped(facts, model), id));\n"
        "        Held.Add(stamp, \"\");\n"
        "        return stamp;\n"
        "    }\n")
elif mutant == "q2":
    # fail open: an audited refusal writes its row and goes on
    sub("            ? [Cs.Statement(Audit(plan.Audit!, denial, plan, source).Await()), .. refusal()]\n",
        "            ? [Cs.Statement(Audit(plan.Audit!, denial, plan, source).Await())]\n")
elif mutant == "q3":
    # fail open above the first parent: a grandparent that is not found is not refused
    sub("        yield return Cs.If(CsEmit.IsNull(Cs.Id(found)), Cs.Body(refusal()));\n",
        "        if (step == 1) yield return Cs.If(CsEmit.IsNull(Cs.Id(found)), Cs.Body(refusal()));\n")
else:
    raise SystemExit("no mutant " + mutant)
path.write_text(text)
