# THROWAWAY (APIL-221): one mutant of the generator, applied to the tree given. Every anchor must be found once.
import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"
PLAN = "McpToolGenerator.Plan.cs"
MAIN = "McpToolGenerator.cs"

MUTANTS = {
    # AC6: a nullable value marked required.
    "m1-nullable-required": (PLAN,
        "private bool ReadRequires(ITypeSymbol type) => BinderFor(type) is { Optional: false };",
        "private bool ReadRequires(ITypeSymbol type) => BinderFor(type) is { Guard: false };"),
    # AC6: three-state read as two-state.
    "m2-three-state-as-two": (PLAN, "return ArgumentRole.ThreeState;", "return ArgumentRole.Scalar;"),
    # AC6: the duplicate check skips body members.
    "m3-duplicate-skips-members": ("ArgumentPlan.cs",
        "[.. Entries.Where(x => x.Sent)", "[.. Entries.Where(x => x.Sent && x.Member is null)"),
    # AC6: Required no longer overrides the plan.
    "m4-required-no-override": (MAIN,
        "                    isRequired = true;\n                    requiredUsed.Add(n);\n",
        "                    requiredUsed.Add(n);\n"),
    # The role picks the reading of an ordinary set (APIL-220 finding F9).
    "m5-set-role-lost": (PLAN,
        "? ArgumentRole.Scalar : ArgumentRole.Set;", "? ArgumentRole.Scalar : ArgumentRole.Scalar;"),
    # AC3: a body member gives the graph no shape.
    "m6-graph-loses-bodies": (PLAN, "return [(INamedTypeSymbol)type];", "return [];"),
    # AC3: the graph reads the plan of the action, which ends at the first refusal.
    "m7-graph-reads-cut-plan": (PLAN,
        "        action.Parameters\n            .Where(",
        "        action.Parameters.Take(PlanOf(action, compilation).Entries.Select(e => e.Ordinal + 1)"
        ".LastOrDefault())\n            .Where("),
    # AC6: the blank guard no longer follows the Required option (round one of the review, finding 5).
    "m9-required-not-demanded": (MAIN,
        "n => groupedSpellings.ContainsKey(n) || requiredArguments.Contains(n, System.StringComparer.Ordinal));\n"
        "            var blank",
        "n => groupedSpellings.ContainsKey(n));\n            var blank"),
    # The Malformed wording given to a class named System.Guid (finding 2).
    "m10-guid-by-name": (MAIN, 'binder.Helper == "GidN" && type.IsValueType && ', 'binder.Helper == "GidN" && '),
    # AC1: a mark read from the binder again (round two of the review, finding 2).
    "m11-mark-from-binder": (MAIN, "var isRequired = mark.Required;", "var isRequired = !binder.Optional;"),
    # Values a peer generator supplies: the parameter, the member, the tool-only parameter, the crash itself.
    "m12-unread-parameter-silent": ("ApiParamDoc.cs",
        "        if (doc.ValuesUnread) return UnreadValues;\n", ""),
    "m13-unread-member-silent": ("ValidationGenerator.cs",
        "if (doc.ValuesUnread)\n", "if (doc.ValuesUnread && kinds.Count == 0)\n"),
    "m14-unread-tool-only": ("ApiParamDoc.cs", "Single || ValuesUnread;", "Single;"),
    "m15-unread-throws": ("ApiParamDoc.cs",
        "array.Kind != TypedConstantKind.Array || array.Values", "array.Values"),
}

tree, name = sys.argv[1], sys.argv[2]
file, old, new = MUTANTS[name]
path = pathlib.Path(tree) / GENERATOR / file
text = path.read_text()
assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
path.write_text(text.replace(old, new))
print(f"applied {name} to {file}")
