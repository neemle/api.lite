# THROWAWAY (APIL-220): one mutant of the generator, applied to the tree given. Every anchor must be found once.
import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"
MEMBERS = "        foreach (var member in Positional(shape))\n        {\n            var entry = PlannedMember("
TOKEN = "[token is null ? Supplied(p, ArgumentRole.Token) : Refused(p, SecondToken(token, p))]"

MUTANTS = {
    # AC6: the second member of every body is left out of the plan.
    "m1-member-left-out": ("ArgumentPlan.cs", MEMBERS,
        MEMBERS.replace("Positional(shape))", "Positional(shape).Where((_, at) => at != 1))")),
    # AC6: the members of a body are planned in the reverse order.
    "m2-member-order": ("ArgumentPlan.cs", MEMBERS,
        MEMBERS.replace("Positional(shape))", "Positional(shape).Reverse())")),
    # AC6: a clearable is marked as a plain optional.
    "m3-clearable-plain": ("ArgumentPlan.cs",
        "if (ClearableArgument(type) is not null || StrictNumericArgument(type) is not null)",
        "if (StrictNumericArgument(type) is not null)"),
    # AC6: the token is listed as an argument.
    "m4-token-as-argument": ("ArgumentPlan.cs", TOKEN, TOKEN.replace("ArgumentRole.Token)", "ArgumentRole.Scalar)")),
    # The crash fix taken out again: its test must be red.
    "m5-no-alias-refusal": ("McpToolGenerator.cs", "                if (aliases[slot].IsEmpty)\n",
        "                if (aliases[slot].IsDefault)\n"),
}

tree, name = sys.argv[1], sys.argv[2]
file, old, new = MUTANTS[name]
path = pathlib.Path(tree) / GENERATOR / file
text = path.read_text()
assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
path.write_text(text.replace(old, new))
print(f"applied {name} to {file}")
