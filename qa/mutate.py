# THROWAWAY (APIL-221 QA): one mutant of the generator, applied to the tree given. Every anchor must be found once.
# These change the mark in the PLAN ENTRY only (not the shared readers), so a red one shows the wrapper reads the plan.
import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"
PLAN = "McpToolGenerator.Plan.cs"
MAIN = "McpToolGenerator.cs"

MUTANTS = {
    "q1-param-set-entry-scalar": (PLAN,
        "Supplied(p, RoleOf(p.Type)) with",
        "Supplied(p, RoleOf(p.Type) == ArgumentRole.Set ? ArgumentRole.Scalar : RoleOf(p.Type)) with"),
    "q2-member-set-entry-scalar": (PLAN,
        "RoleOf(member.Type), p.Ordinal,",
        "RoleOf(member.Type) == ArgumentRole.Set ? ArgumentRole.Scalar : RoleOf(member.Type), p.Ordinal,"),
    "q3-param-entry-required-flipped": (PLAN,
        "Required = ReadRequires(p.Type),", "Required = !ReadRequires(p.Type),"),
    "q4-member-three-state-entry-scalar": (PLAN,
        "RoleOf(member.Type), p.Ordinal,",
        "RoleOf(member.Type) == ArgumentRole.ThreeState ? ArgumentRole.Scalar : RoleOf(member.Type), p.Ordinal,"),
    "q5-param-entry-nullable-lost": (PLAN,
        "Nullable = ValidTargets.IsAnnotated(p.Type),", "Nullable = false,"),
    "q6-member-entry-nullable-lost": (PLAN,
        "ValidTargets.IsAnnotated(member.Type), DemandOf(member)", "false, DemandOf(member)"),
    "q7-map-required-not-reset": (PLAN,
        "return entry with { Role = ArgumentRole.Map, Required = false };",
        "return entry with { Role = ArgumentRole.Map };"),
    "q8-duplicate-ignores-aliases": (MAIN,
        "plan.Twice(x => Spelled(aliases, x))", "plan.Twice(x => new[] { x.Name })"),
    "q9-graph-own-filter-removed": ("BodyGraph.cs",
        "binder.PlannedShapes(action, compilation, Supplied)", "binder.PlannedShapes(action, compilation)"),
    "q10-graph-loses-shape-sets": (PLAN,
        "return [ShapeSetElement(type)!];", "return [];"),
    "q11-graph-loses-token-named-shape": (PLAN,
        "BodyShapeOf(type) is { } named ? [named] : [];", "BodyShapeOf(type) is { } named ? [] : [];"),
    "q12-duplicate-skips-parameters": ("ArgumentPlan.cs",
        "[.. Entries.Where(x => x.Sent)", "[.. Entries.Where(x => x.Sent && x.Member is not null)"),
    "q13-set-role-not-passed": (MAIN,
        "role is ArgumentRole.Set or ArgumentRole.ShapeSet ?", "role is ArgumentRole.ShapeSet ?"),
    "q14-malformed-ignores-nullable": (MAIN,
        "type.IsValueType && mark.Nullable && ", "type.IsValueType && "),
}

tree, name = sys.argv[1], sys.argv[2]
if name == "list":
    print(" ".join(MUTANTS))
    sys.exit(0)
file, old, new = MUTANTS[name]
path = pathlib.Path(tree) / GENERATOR / file
text = path.read_text()
assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
path.write_text(text.replace(old, new))
print(f"applied {name} to {file}")
